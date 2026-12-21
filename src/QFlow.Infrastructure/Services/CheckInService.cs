using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

public class CheckInService : ICheckInService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly INotificationService _notifications;
    private readonly IQueueEvents _events;
    private readonly IActivityLogService _log;

    public CheckInService(ApplicationDbContext db, IClock clock, INotificationService notifications,
        IQueueEvents events, IActivityLogService log)
    {
        _db = db;
        _clock = clock;
        _notifications = notifications;
        _events = events;
        _log = log;
    }

    public async Task<ServiceResult<CheckInResultDto>> CheckInCustomerAsync(string customerId, int appointmentId)
    {
        var owns = await _db.Appointments.AnyAsync(a => a.AppointmentId == appointmentId && a.CustomerId == customerId);
        if (!owns) return ServiceResult<CheckInResultDto>.Fail("Appointment not found.");

        return await PerformAsync(appointmentId, staffOverride: false, customerId);
    }

    public async Task<ServiceResult<CheckInResultDto>> CheckInAtKioskAsync(int branchId, string referenceOrTicket)
    {
        var input = (referenceOrTicket ?? string.Empty).Trim().ToUpperInvariant();
        if (input.Length == 0) return ServiceResult<CheckInResultDto>.Fail("Please enter your booking reference or ticket number.");

        var today = _clock.Today;
        var appointmentId = await _db.Appointments.AsNoTracking()
            .Where(a => a.BranchId == branchId &&
                        (a.BookingReference == input || (a.AppointmentDate == today && a.Ticket!.TicketNumber == input)))
            .Select(a => (int?)a.AppointmentId)
            .FirstOrDefaultAsync();

        if (appointmentId == null)
        {
            return ServiceResult<CheckInResultDto>.Fail("We could not find that booking at this branch. Please check the reference or ask a service agent.");
        }

        return await PerformAsync(appointmentId.Value, staffOverride: false, "kiosk");
    }

    public async Task<ServiceResult<CheckInResultDto>> CheckInByStaffAsync(ActingUser actor, int appointmentId)
    {
        var branchId = await _db.Appointments.AsNoTracking()
            .Where(a => a.AppointmentId == appointmentId)
            .Select(a => (int?)a.BranchId)
            .FirstOrDefaultAsync();

        if (branchId == null || !Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId.Value))
        {
            return ServiceResult<CheckInResultDto>.Fail("Appointment not found.");
        }

        // Agents may check customers in after the normal window has closed (late arrivals).
        return await PerformAsync(appointmentId, staffOverride: true, actor.Id);
    }

    private async Task<ServiceResult<CheckInResultDto>> PerformAsync(int appointmentId, bool staffOverride, string performedBy)
    {
        var appointment = await _db.Appointments.AsNoTracking()
            .Include(a => a.Ticket).Include(a => a.Branch).ThenInclude(b => b.Settings)
            .FirstOrDefaultAsync(a => a.AppointmentId == appointmentId);

        if (appointment?.Ticket == null) return ServiceResult<CheckInResultDto>.Fail("Appointment not found.");

        var ticket = appointment.Ticket;
        if (appointment.Status != AppointmentStatus.Confirmed || ticket.QueueStatus != QueueStatus.Confirmed)
        {
            return ServiceResult<CheckInResultDto>.Fail("This appointment is already checked in or is no longer eligible for check-in.");
        }

        if (appointment.AppointmentDate != _clock.Today)
        {
            return ServiceResult<CheckInResultDto>.Fail("You can only check in on the day of your appointment.");
        }

        var settings = appointment.Branch.Settings ?? new BranchSettings();
        var window = CheckInWindow.Evaluate(appointment.StartLocal, _clock.LocalNow,
            settings.CheckInOpensMinutesBefore, settings.CheckInClosesMinutesAfter);

        if (window == CheckInWindowState.Early && !staffOverride)
        {
            var opens = appointment.StartLocal.AddMinutes(-settings.CheckInOpensMinutesBefore);
            return ServiceResult<CheckInResultDto>.Fail($"Check-in opens at {opens:HH:mm}. Please try again closer to your appointment time.");
        }

        if (window == CheckInWindowState.Late && !staffOverride)
        {
            return ServiceResult<CheckInResultDto>.Fail("The check-in window for this appointment has closed. Please speak to a service agent.");
        }

        if (!QueueStatusRules.CanTransition(QueueStatus.Confirmed, QueueStatus.CheckedIn) ||
            !QueueStatusRules.CanTransition(QueueStatus.CheckedIn, QueueStatus.Waiting))
        {
            return ServiceResult<CheckInResultDto>.Fail("This appointment cannot be checked in.");
        }

        var now = _clock.UtcNow;

        // Atomic: only one concurrent check-in can move the ticket out of Confirmed.
        var updated = await _db.QueueTickets
            .Where(t => t.QueueTicketId == ticket.QueueTicketId && t.QueueStatus == QueueStatus.Confirmed)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.QueueStatus, QueueStatus.Waiting)
                .SetProperty(t => t.CheckInTime, (DateTime?)now));

        if (updated == 0)
        {
            return ServiceResult<CheckInResultDto>.Fail("This appointment is already checked in.");
        }

        await _db.Appointments.Where(a => a.AppointmentId == appointmentId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, AppointmentStatus.CheckedIn)
                .SetProperty(a => a.UpdatedAt, now));

        await _notifications.NotifyAsync(appointment.CustomerId, NotificationType.CheckedIn,
            $"You are checked in. Your ticket number is {ticket.TicketNumber}. Track your place in the queue on your dashboard.",
            $"checkin:{ticket.QueueTicketId}", appointmentId);
        await _log.LogAsync(performedBy, "Checked in", nameof(QueueTicket), ticket.QueueTicketId.ToString(), ticket.TicketNumber);
        await _events.OnQueueChangedAsync(appointment.BranchId, appointment.AppointmentDate);

        return ServiceResult<CheckInResultDto>.Ok(new CheckInResultDto
        {
            TicketNumber = ticket.TicketNumber,
            Message = $"Checked in. Your ticket number is {ticket.TicketNumber}."
        });
    }
}
