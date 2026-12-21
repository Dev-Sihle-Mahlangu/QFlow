using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>
/// Queue commands: call, start, complete and no-show.
/// Every state change is an atomic conditional update (UPDATE ... WHERE status = expected), so two agents
/// can never call or serve the same ticket, and an agent counter can never take two customers at once.
/// </summary>
public class QueueService : IQueueService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly IQueueQueryService _queries;
    private readonly INotificationService _notifications;
    private readonly IQueueEvents _events;
    private readonly IActivityLogService _log;

    public QueueService(ApplicationDbContext db, IClock clock, IQueueQueryService queries,
        INotificationService notifications, IQueueEvents events, IActivityLogService log)
    {
        _db = db;
        _clock = clock;
        _queries = queries;
        _notifications = notifications;
        _events = events;
        _log = log;
    }

    public async Task<ServiceResult<QueueItemDto>> CallNextAsync(ActingUser actor)
    {
        var counter = await GetActorCounterAsync(actor);
        if (counter == null) return ServiceResult<QueueItemDto>.Fail("You do not have a service counter assigned. Please contact your branch manager.");

        var counterError = CounterBlockReason(counter);
        if (counterError != null) return ServiceResult<QueueItemDto>.Fail(counterError);

        if (!await TryClaimCounterAsync(counter.CounterId))
        {
            return ServiceResult<QueueItemDto>.Fail("Your counter is busy. Finish or release the current customer first.");
        }

        var success = false;
        try
        {
            var today = _clock.Today;
            var supported = counter.Services.Select(s => s.ServiceId).ToHashSet();
            var ordered = await _queries.GetWaitingOrderedAsync(counter.BranchId, today);

            foreach (var candidate in ordered.Where(c => supported.Contains(c.ServiceId)))
            {
                if (await TryClaimTicketAsync(candidate.TicketId, counter.CounterId))
                {
                    success = true;
                    return await AfterCallAsync(actor, candidate.TicketId, counter, today);
                }
            }

            return ServiceResult<QueueItemDto>.Fail("There are no customers waiting for the services at your counter.");
        }
        finally
        {
            if (!success) await ReleaseCounterAsync(counter.CounterId);
        }
    }

    public async Task<ServiceResult<QueueItemDto>> CallTicketAsync(ActingUser actor, int ticketId)
    {
        var counter = await GetActorCounterAsync(actor);
        if (counter == null) return ServiceResult<QueueItemDto>.Fail("You do not have a service counter assigned.");

        var ticket = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueTicketId == ticketId)
            .Select(t => new { t.BranchId, t.ServiceId, t.QueueStatus, t.QueueDate })
            .FirstOrDefaultAsync();

        if (ticket == null || ticket.BranchId != counter.BranchId) return ServiceResult<QueueItemDto>.Fail("Ticket not found.");
        if (ticket.QueueStatus != QueueStatus.Waiting) return ServiceResult<QueueItemDto>.Fail("This ticket is not waiting. It may already have been called.");
        if (!counter.Services.Any(s => s.ServiceId == ticket.ServiceId))
        {
            return ServiceResult<QueueItemDto>.Fail("Your counter does not support this ticket's service.");
        }

        var counterError = CounterBlockReason(counter);
        if (counterError != null) return ServiceResult<QueueItemDto>.Fail(counterError);

        if (!await TryClaimCounterAsync(counter.CounterId))
        {
            return ServiceResult<QueueItemDto>.Fail("Your counter is busy. Finish or release the current customer first.");
        }

        if (!await TryClaimTicketAsync(ticketId, counter.CounterId))
        {
            await ReleaseCounterAsync(counter.CounterId);
            return ServiceResult<QueueItemDto>.Fail("This ticket was just called by another agent.");
        }

        await _log.LogAsync(actor.Id, "Called ticket by number", nameof(QueueTicket), ticketId.ToString());
        return await AfterCallAsync(actor, ticketId, counter, ticket.QueueDate);
    }

    public async Task<ServiceResult> StartAsync(ActingUser actor, int ticketId)
    {
        var ticket = await LoadOperableTicketAsync(actor, ticketId);
        if (ticket == null) return ServiceResult.Fail("Ticket not found.");
        if (!QueueStatusRules.CanTransition(ticket.QueueStatus, QueueStatus.InService))
        {
            return ServiceResult.Fail("This ticket cannot be started in its current state.");
        }

        var now = _clock.UtcNow;
        var updated = await _db.QueueTickets
            .Where(t => t.QueueTicketId == ticketId && t.QueueStatus == QueueStatus.Called)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.QueueStatus, QueueStatus.InService)
                .SetProperty(t => t.ServiceStartTime, (DateTime?)now));

        if (updated == 0) return ServiceResult.Fail("This ticket is no longer in the called state.");

        await SetAppointmentStatusAsync(ticket.AppointmentId, AppointmentStatus.InService, now);
        await _events.OnQueueChangedAsync(ticket.BranchId, ticket.QueueDate);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> CompleteAsync(ActingUser actor, int ticketId, string? notes)
    {
        var ticket = await LoadOperableTicketAsync(actor, ticketId);
        if (ticket == null) return ServiceResult.Fail("Ticket not found.");
        if (!QueueStatusRules.CanTransition(ticket.QueueStatus, QueueStatus.Completed))
        {
            return ServiceResult.Fail("Only a service that is in progress can be completed.");
        }

        var now = _clock.UtcNow;
        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : (notes.Trim().Length > 500 ? notes.Trim()[..500] : notes.Trim());

        var updated = await _db.QueueTickets
            .Where(t => t.QueueTicketId == ticketId && t.QueueStatus == QueueStatus.InService)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.QueueStatus, QueueStatus.Completed)
                .SetProperty(t => t.ServiceEndTime, (DateTime?)now)
                .SetProperty(t => t.ServiceNotes, cleanNotes));

        if (updated == 0) return ServiceResult.Fail("This service has already been completed.");

        await SetAppointmentStatusAsync(ticket.AppointmentId, AppointmentStatus.Completed, now);
        if (ticket.CounterId.HasValue) await ReleaseCounterAsync(ticket.CounterId.Value);

        await _notifications.NotifyAsync(ticket.CustomerId, NotificationType.Completed,
            $"Your service for ticket {ticket.TicketNumber} is complete. Thank you for using QFlow.",
            $"completed:{ticketId}", ticket.AppointmentId);
        await _log.LogAsync(actor.Id, "Completed service", nameof(QueueTicket), ticketId.ToString(), ticket.TicketNumber);
        await _events.OnQueueChangedAsync(ticket.BranchId, ticket.QueueDate);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> NoShowAsync(ActingUser actor, int ticketId)
    {
        var ticket = await LoadOperableTicketAsync(actor, ticketId);
        if (ticket == null) return ServiceResult.Fail("Ticket not found.");
        if (!QueueStatusRules.CanTransition(ticket.QueueStatus, QueueStatus.NoShow))
        {
            return ServiceResult.Fail("This ticket can no longer be marked as a no-show.");
        }

        if (ticket.QueueStatus == QueueStatus.Confirmed)
        {
            // A customer who never checked in can only be marked absent once the grace period has passed.
            var grace = await _db.BranchSettings.Where(s => s.BranchId == ticket.BranchId)
                .Select(s => (int?)s.NoShowGraceMinutes).FirstOrDefaultAsync() ?? 15;
            if (_clock.LocalNow < ticket.ScheduledLocal.AddMinutes(grace))
            {
                return ServiceResult.Fail($"The customer can be marked absent {grace} minutes after the scheduled time ({ticket.ScheduledLocal.AddMinutes(grace):HH:mm}).");
            }
        }

        var now = _clock.UtcNow;
        var updated = await _db.QueueTickets
            .Where(t => t.QueueTicketId == ticketId && QueueStatusRules.NoShowAllowedFrom.Contains(t.QueueStatus))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.QueueStatus, QueueStatus.NoShow)
                .SetProperty(t => t.NoShowTime, (DateTime?)now));

        if (updated == 0) return ServiceResult.Fail("This ticket can no longer be marked as a no-show.");

        await SetAppointmentStatusAsync(ticket.AppointmentId, AppointmentStatus.NoShow, now);
        if (ticket.CounterId.HasValue && ticket.QueueStatus == QueueStatus.Called) await ReleaseCounterAsync(ticket.CounterId.Value);

        await _notifications.NotifyAsync(ticket.CustomerId, NotificationType.NoShow,
            $"Ticket {ticket.TicketNumber} was marked as missed because you were not available. Please book a new appointment if you still need this service.",
            $"noshow:{ticketId}", ticket.AppointmentId);
        await _log.LogAsync(actor.Id, "Marked no-show", nameof(QueueTicket), ticketId.ToString(), ticket.TicketNumber);
        await _events.OnQueueChangedAsync(ticket.BranchId, ticket.QueueDate);
        return ServiceResult.Ok();
    }

    // ---------- helpers ----------

    private async Task<ServiceCounter?> GetActorCounterAsync(ActingUser actor)
    {
        if (actor.BranchId == null) return null;
        return await _db.ServiceCounters.AsNoTracking().Include(c => c.Services)
            .FirstOrDefaultAsync(c => c.AssignedAgentId == actor.Id && c.BranchId == actor.BranchId);
    }

    private static string? CounterBlockReason(ServiceCounter counter) => counter.Status switch
    {
        CounterStatus.Offline => "Your counter is offline. Set it to available before calling customers.",
        CounterStatus.Closed => "Your counter is closed. Ask your branch manager to open it.",
        _ => null
    };

    private async Task<bool> TryClaimCounterAsync(int counterId)
    {
        var rows = await _db.ServiceCounters
            .Where(c => c.CounterId == counterId && c.Status == CounterStatus.Available)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CounterStatus.Busy));
        return rows == 1;
    }

    private async Task ReleaseCounterAsync(int counterId)
    {
        await _db.ServiceCounters
            .Where(c => c.CounterId == counterId && c.Status == CounterStatus.Busy)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CounterStatus.Available));
    }

    private async Task<bool> TryClaimTicketAsync(int ticketId, int counterId)
    {
        var now = _clock.UtcNow;
        var rows = await _db.QueueTickets
            .Where(t => t.QueueTicketId == ticketId && t.QueueStatus == QueueStatus.Waiting)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.QueueStatus, QueueStatus.Called)
                .SetProperty(t => t.CounterId, (int?)counterId)
                .SetProperty(t => t.CalledTime, (DateTime?)now));
        return rows == 1;
    }

    private async Task<ServiceResult<QueueItemDto>> AfterCallAsync(ActingUser actor, int ticketId, ServiceCounter counter, DateOnly date)
    {
        var info = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueTicketId == ticketId)
            .Select(t => new
            {
                t.TicketNumber,
                t.AppointmentId,
                t.Appointment.CustomerId,
                ServiceName = t.Service.ServiceName,
                First = t.Appointment.Customer.FirstName,
                Last = t.Appointment.Customer.LastName
            })
            .FirstAsync();

        await _notifications.NotifyAsync(info.CustomerId, NotificationType.Called,
            $"Ticket {info.TicketNumber} is now being called. Please go to Counter {counter.CounterNumber}.",
            $"called:{ticketId}", info.AppointmentId);
        await _events.OnQueueChangedAsync(counter.BranchId, date);

        return ServiceResult<QueueItemDto>.Ok(new QueueItemDto
        {
            TicketId = ticketId,
            AppointmentId = info.AppointmentId,
            TicketNumber = info.TicketNumber,
            ServiceName = info.ServiceName,
            Status = QueueStatus.Called.ToString(),
            CounterNumber = counter.CounterNumber.ToString(),
            CustomerName = $"{info.First} {info.Last}".Trim()
        });
    }

    private Task SetAppointmentStatusAsync(int appointmentId, AppointmentStatus status, DateTime now) =>
        _db.Appointments.Where(a => a.AppointmentId == appointmentId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, status)
                .SetProperty(a => a.UpdatedAt, now));

    private class OperableTicket
    {
        public int QueueTicketId { get; set; }
        public int AppointmentId { get; set; }
        public int BranchId { get; set; }
        public DateOnly QueueDate { get; set; }
        public string TicketNumber { get; set; } = "";
        public QueueStatus QueueStatus { get; set; }
        public int? CounterId { get; set; }
        public string CustomerId { get; set; } = "";
        public DateTime ScheduledLocal { get; set; }
    }

    /// <summary>Loads a ticket the actor is allowed to operate on (same branch; agents only on their own counter).</summary>
    private async Task<OperableTicket?> LoadOperableTicketAsync(ActingUser actor, int ticketId)
    {
        var row = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueTicketId == ticketId)
            .Select(t => new
            {
                t.QueueTicketId,
                t.AppointmentId,
                t.BranchId,
                t.QueueDate,
                t.TicketNumber,
                t.QueueStatus,
                t.CounterId,
                CounterAgentId = t.Counter!.AssignedAgentId,
                t.Appointment.CustomerId,
                t.Appointment.AppointmentDate,
                t.Appointment.AppointmentTime
            })
            .FirstOrDefaultAsync();

        if (row == null) return null;
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, row.BranchId)) return null;

        // Managers and admins can step in; agents may only operate tickets on their own counter (or not-yet-called tickets for no-show).
        var privileged = actor.IsAdmin || actor.IsManager;
        if (!privileged && row.CounterId.HasValue && row.CounterAgentId != actor.Id) return null;

        return new OperableTicket
        {
            QueueTicketId = row.QueueTicketId,
            AppointmentId = row.AppointmentId,
            BranchId = row.BranchId,
            QueueDate = row.QueueDate,
            TicketNumber = row.TicketNumber,
            QueueStatus = row.QueueStatus,
            CounterId = row.CounterId,
            CustomerId = row.CustomerId,
            ScheduledLocal = row.AppointmentDate.ToDateTime(row.AppointmentTime)
        };
    }
}
