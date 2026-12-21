using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

public class AppointmentService : IAppointmentService
{
    private const int MinimumLeadMinutes = 15;

    private static readonly AppointmentStatus[] ActiveStatuses =
        { AppointmentStatus.Booked, AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn, AppointmentStatus.InService };

    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly ITicketNumberService _tickets;
    private readonly INotificationService _notifications;
    private readonly IQueueEvents _events;
    private readonly IActivityLogService _log;
    private readonly ILogger<AppointmentService> _logger;

    public AppointmentService(ApplicationDbContext db, IClock clock, ITicketNumberService tickets,
        INotificationService notifications, IQueueEvents events, IActivityLogService log, ILogger<AppointmentService> logger)
    {
        _db = db;
        _clock = clock;
        _tickets = tickets;
        _notifications = notifications;
        _events = events;
        _log = log;
        _logger = logger;
    }

    // ---------- Availability ----------

    private class SlotContext
    {
        public Branch Branch { get; init; } = null!;
        public BranchSettings Settings { get; init; } = null!;
        public BranchService BranchService { get; init; } = null!;
        public List<BranchOperatingHours> Hours { get; init; } = new();
        public List<BranchClosure> Closures { get; init; } = new();
        public int CounterCount { get; init; }
        public List<Appointment> Appointments { get; init; } = new();
    }

    private async Task<SlotContext?> LoadContextAsync(int branchId, int serviceId, DateOnly from, DateOnly to)
    {
        var branch = await _db.Branches.AsNoTracking()
            .Include(b => b.Settings).Include(b => b.Organisation)
            .FirstOrDefaultAsync(b => b.BranchId == branchId && b.IsActive && b.Organisation.IsActive);
        if (branch == null) return null;

        var branchService = await _db.BranchServices.AsNoTracking().Include(x => x.Service)
            .FirstOrDefaultAsync(x => x.BranchId == branchId && x.ServiceId == serviceId && x.IsActive && x.Service.IsActive);
        if (branchService == null) return null;

        var hours = await _db.BranchOperatingHours.AsNoTracking().Where(h => h.BranchId == branchId).ToListAsync();

        var rangeStart = from.ToDateTime(TimeOnly.MinValue);
        var rangeEnd = to.ToDateTime(new TimeOnly(23, 59));
        var closures = await _db.BranchClosures.AsNoTracking()
            .Where(c => c.BranchId == branchId && c.EndDateTime >= rangeStart && c.StartDateTime <= rangeEnd)
            .ToListAsync();

        var counterCount = await _db.CounterServices.CountAsync(cs =>
            cs.ServiceId == serviceId && cs.Counter.BranchId == branchId && cs.Counter.Status != CounterStatus.Closed);

        var appointments = await _db.Appointments.AsNoTracking()
            .Where(a => a.BranchId == branchId && a.ServiceId == serviceId &&
                        a.AppointmentDate >= from && a.AppointmentDate <= to &&
                        a.Status != AppointmentStatus.Cancelled && a.Status != AppointmentStatus.NoShow)
            .ToListAsync();

        return new SlotContext
        {
            Branch = branch,
            Settings = branch.Settings ?? new BranchSettings(),
            BranchService = branchService,
            Hours = hours,
            Closures = closures,
            CounterCount = counterCount,
            Appointments = appointments
        };
    }

    private List<SlotDto> ComputeSlots(SlotContext ctx, DateOnly date, int? excludeAppointmentId)
    {
        var slots = new List<SlotDto>();
        var today = _clock.Today;

        if (date < today || date > today.AddDays(ctx.Settings.MaxAdvanceBookingDays)) return slots;

        var hours = ctx.Hours.FirstOrDefault(h => h.DayOfWeek == date.DayOfWeek);
        if (hours == null || hours.IsClosed || ctx.CounterCount == 0) return slots;

        var dayAppointments = ctx.Appointments
            .Where(a => a.AppointmentDate == date && a.AppointmentId != (excludeAppointmentId ?? 0))
            .ToList();

        var dailyRemaining = int.MaxValue;
        if (ctx.BranchService.DailyCapacity > 0)
        {
            dailyRemaining = ctx.BranchService.DailyCapacity - dayAppointments.Count;
            if (dailyRemaining <= 0) return slots;
        }

        var duration = ctx.BranchService.DurationMinutes;
        var earliest = _clock.LocalNow.AddMinutes(MinimumLeadMinutes);

        foreach (var start in SlotCalculator.GenerateStartTimes(hours.OpeningTime, hours.ClosingTime, duration, ctx.Settings.SlotIntervalMinutes))
        {
            var startDt = date.ToDateTime(start);
            var endDt = startDt.AddMinutes(duration);

            if (startDt < earliest) continue;
            if (ctx.Closures.Any(c => c.StartDateTime < endDt && startDt < c.EndDateTime)) continue;

            var used = dayAppointments.Count(a => SlotCalculator.Overlaps(a.AppointmentTime, a.DurationMinutes, start, duration));
            var remaining = Math.Min(ctx.CounterCount - used, dailyRemaining);
            if (remaining > 0)
            {
                slots.Add(new SlotDto(start.ToString("HH:mm"), remaining));
            }
        }

        return slots;
    }

    public async Task<IReadOnlyList<string>> GetAvailableDatesAsync(int branchId, int serviceId)
    {
        var today = _clock.Today;
        var settings = await _db.BranchSettings.AsNoTracking().FirstOrDefaultAsync(s => s.BranchId == branchId);
        var maxDays = settings?.MaxAdvanceBookingDays ?? 30;
        var last = today.AddDays(maxDays);

        var ctx = await LoadContextAsync(branchId, serviceId, today, last);
        if (ctx == null) return Array.Empty<string>();

        var dates = new List<string>();
        for (var d = today; d <= last; d = d.AddDays(1))
        {
            if (ComputeSlots(ctx, d, null).Count > 0)
            {
                dates.Add(d.ToString("yyyy-MM-dd"));
            }
        }

        return dates;
    }

    public async Task<IReadOnlyList<SlotDto>> GetAvailableSlotsAsync(int branchId, int serviceId, DateOnly date)
    {
        var ctx = await LoadContextAsync(branchId, serviceId, date, date);
        return ctx == null ? Array.Empty<SlotDto>() : ComputeSlots(ctx, date, null);
    }

    // ---------- Booking ----------

    public async Task<ServiceResult<AppointmentDto>> BookAsync(string customerId, BookingRequest request)
    {
        if (!DateParsing.TryParse(request.Date, request.Time, out var date, out var time))
        {
            return ServiceResult<AppointmentDto>.Fail("Please choose a valid date and time.");
        }

        int appointmentId;
        int branchId = request.BranchId;
        string ticketNumber;
        string reference;
        string serviceName;
        string branchName;

        using (await KeyedLock.AcquireAsync(LockKey(branchId, date)))
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var ctx = await LoadContextAsync(request.BranchId, request.ServiceId, date, date);
                if (ctx == null)
                {
                    return ServiceResult<AppointmentDto>.Fail("This service is not available at the selected branch.");
                }

                var slot = ComputeSlots(ctx, date, null).FirstOrDefault(s => s.Time == time.ToString("HH:mm"));
                if (slot == null)
                {
                    return ServiceResult<AppointmentDto>.Fail("Sorry, that time slot is no longer available. Please choose another.");
                }

                var duration = ctx.BranchService.DurationMinutes;
                if (await CustomerHasOverlapAsync(customerId, date, time, duration, null))
                {
                    return ServiceResult<AppointmentDto>.Fail("You already have an appointment that overlaps this time.");
                }

                var service = ctx.BranchService.Service;
                reference = await NewUniqueReferenceAsync();
                var now = _clock.UtcNow;

                var appointment = new Appointment
                {
                    CustomerId = customerId,
                    BranchId = request.BranchId,
                    ServiceId = request.ServiceId,
                    BookingReference = reference,
                    AppointmentDate = date,
                    AppointmentTime = time,
                    DurationMinutes = duration,
                    Status = AppointmentStatus.Confirmed,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _db.Appointments.Add(appointment);
                await _db.SaveChangesAsync();

                ticketNumber = await _tickets.NextTicketNumberAsync(request.BranchId, date, service.TicketPrefix);

                _db.QueueTickets.Add(new QueueTicket
                {
                    AppointmentId = appointment.AppointmentId,
                    BranchId = request.BranchId,
                    ServiceId = request.ServiceId,
                    TicketNumber = ticketNumber,
                    QueueDate = date,
                    QueueStatus = QueueStatus.Confirmed
                });
                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                appointmentId = appointment.AppointmentId;
                serviceName = service.ServiceName;
                branchName = ctx.Branch.BranchName;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Booking failed for customer {CustomerId}.", customerId);
                return ServiceResult<AppointmentDto>.Fail("We could not complete your booking. Please try again.");
            }
        }

        await _notifications.NotifyAsync(customerId, NotificationType.Booked,
            $"Your {serviceName} appointment at {branchName} is booked for {date:ddd d MMM} at {time:HH:mm}. Ticket {ticketNumber}, reference {reference}.",
            $"booked:{appointmentId}", appointmentId);
        await _log.LogAsync(customerId, "Booked appointment", nameof(Appointment), appointmentId.ToString(), reference);
        await _events.OnQueueChangedAsync(branchId, date);

        var dto = await GetForCustomerAsync(customerId, appointmentId);
        return ServiceResult<AppointmentDto>.Ok(dto!);
    }

    // ---------- Cancel ----------

    public Task<ServiceResult> CancelAsync(string customerId, int appointmentId) =>
        CancelCoreAsync(appointmentId, customerId, null);

    public Task<ServiceResult> CancelByStaffAsync(ActingUser actor, int appointmentId) =>
        CancelCoreAsync(appointmentId, null, actor);

    private async Task<ServiceResult> CancelCoreAsync(int appointmentId, string? customerId, ActingUser? staff)
    {
        var peek = await _db.Appointments.AsNoTracking()
            .Where(a => a.AppointmentId == appointmentId)
            .Select(a => new { a.BranchId, a.AppointmentDate, a.CustomerId })
            .FirstOrDefaultAsync();

        if (peek == null || (customerId != null && peek.CustomerId != customerId))
        {
            return ServiceResult.Fail("Appointment not found.");
        }

        if (staff != null && !Access.CanAccessBranch(staff.IsAdmin, staff.BranchId, peek.BranchId))
        {
            return ServiceResult.Fail("Appointment not found.");
        }

        using (await KeyedLock.AcquireAsync(LockKey(peek.BranchId, peek.AppointmentDate)))
        {
            var appointment = await _db.Appointments
                .Include(a => a.Ticket).Include(a => a.Branch).ThenInclude(b => b.Settings)
                .FirstOrDefaultAsync(a => a.AppointmentId == appointmentId);

            if (appointment?.Ticket == null) return ServiceResult.Fail("Appointment not found.");
            var ticket = appointment.Ticket;

            if (customerId != null)
            {
                if (appointment.Status != AppointmentStatus.Confirmed)
                {
                    return ServiceResult.Fail("Only upcoming appointments that have not been checked in can be cancelled.");
                }

                var cutoff = appointment.Branch.Settings?.CancelCutoffMinutes ?? 60;
                if ((appointment.StartLocal - _clock.LocalNow).TotalMinutes < cutoff)
                {
                    return ServiceResult.Fail($"Appointments can only be cancelled at least {cutoff} minutes before they start.");
                }
            }

            if (!QueueStatusRules.CanTransition(ticket.QueueStatus, QueueStatus.Cancelled))
            {
                return ServiceResult.Fail("This appointment can no longer be cancelled.");
            }

            appointment.Status = AppointmentStatus.Cancelled;
            appointment.UpdatedAt = _clock.UtcNow;
            ticket.QueueStatus = QueueStatus.Cancelled;

            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                return ServiceResult.Fail("This appointment was just updated by someone else. Please refresh and try again.");
            }
        }

        await _notifications.NotifyAsync(peek.CustomerId, NotificationType.Cancelled,
            $"Your appointment on {peek.AppointmentDate:ddd d MMM} was cancelled.",
            $"cancelled:{appointmentId}", appointmentId);
        await _log.LogAsync(staff?.Id ?? customerId, "Cancelled appointment", nameof(Appointment), appointmentId.ToString());
        await _events.OnQueueChangedAsync(peek.BranchId, peek.AppointmentDate);
        return ServiceResult.Ok();
    }

    // ---------- Reschedule ----------

    public async Task<ServiceResult<AppointmentDto>> RescheduleAsync(string customerId, int appointmentId, RescheduleRequest request)
    {
        if (!DateParsing.TryParse(request.Date, request.Time, out var newDate, out var newTime))
        {
            return ServiceResult<AppointmentDto>.Fail("Please choose a valid date and time.");
        }

        var peek = await _db.Appointments.AsNoTracking()
            .Where(a => a.AppointmentId == appointmentId && a.CustomerId == customerId)
            .Select(a => new { a.BranchId, a.ServiceId, a.AppointmentDate })
            .FirstOrDefaultAsync();
        if (peek == null) return ServiceResult<AppointmentDto>.Fail("Appointment not found.");

        var oldDate = peek.AppointmentDate;
        string newTicketNumber;

        using (await KeyedLock.AcquireAsync(LockKey(peek.BranchId, oldDate), LockKey(peek.BranchId, newDate)))
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var appointment = await _db.Appointments
                    .Include(a => a.Ticket).Include(a => a.Service).Include(a => a.Branch).ThenInclude(b => b.Settings)
                    .FirstOrDefaultAsync(a => a.AppointmentId == appointmentId && a.CustomerId == customerId);

                if (appointment?.Ticket == null) return ServiceResult<AppointmentDto>.Fail("Appointment not found.");

                if (appointment.Status != AppointmentStatus.Confirmed)
                {
                    return ServiceResult<AppointmentDto>.Fail("Only upcoming appointments that have not been checked in can be rescheduled.");
                }

                var cutoff = appointment.Branch.Settings?.CancelCutoffMinutes ?? 60;
                if ((appointment.StartLocal - _clock.LocalNow).TotalMinutes < cutoff)
                {
                    return ServiceResult<AppointmentDto>.Fail($"Appointments can only be rescheduled at least {cutoff} minutes before they start.");
                }

                var ctx = await LoadContextAsync(appointment.BranchId, appointment.ServiceId, newDate, newDate);
                if (ctx == null) return ServiceResult<AppointmentDto>.Fail("This service is no longer available at the branch.");

                var slot = ComputeSlots(ctx, newDate, appointment.AppointmentId).FirstOrDefault(s => s.Time == newTime.ToString("HH:mm"));
                if (slot == null)
                {
                    return ServiceResult<AppointmentDto>.Fail("Sorry, that time slot is not available. Please choose another.");
                }

                var duration = ctx.BranchService.DurationMinutes;
                if (await CustomerHasOverlapAsync(customerId, newDate, newTime, duration, appointment.AppointmentId))
                {
                    return ServiceResult<AppointmentDto>.Fail("You already have an appointment that overlaps this time.");
                }

                appointment.AppointmentDate = newDate;
                appointment.AppointmentTime = newTime;
                appointment.DurationMinutes = duration;
                appointment.UpdatedAt = _clock.UtcNow;

                if (newDate != oldDate)
                {
                    appointment.Ticket.QueueDate = newDate;
                    appointment.Ticket.TicketNumber = await _tickets.NextTicketNumberAsync(appointment.BranchId, newDate, appointment.Service.TicketPrefix);
                }

                newTicketNumber = appointment.Ticket.TicketNumber;
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                return ServiceResult<AppointmentDto>.Fail("This appointment was just updated by someone else. Please refresh and try again.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reschedule failed for appointment {AppointmentId}.", appointmentId);
                return ServiceResult<AppointmentDto>.Fail("We could not reschedule your appointment. Please try again.");
            }
        }

        await _notifications.NotifyAsync(customerId, NotificationType.Rescheduled,
            $"Your appointment was rescheduled to {newDate:ddd d MMM} at {newTime:HH:mm}. Ticket {newTicketNumber}.",
            $"rescheduled:{appointmentId}:{newDate:yyyyMMdd}{newTime:HHmm}", appointmentId);
        await _log.LogAsync(customerId, "Rescheduled appointment", nameof(Appointment), appointmentId.ToString());
        await _events.OnQueueChangedAsync(peek.BranchId, oldDate);
        if (newDate != oldDate) await _events.OnQueueChangedAsync(peek.BranchId, newDate);

        var dto = await GetForCustomerAsync(customerId, appointmentId);
        return ServiceResult<AppointmentDto>.Ok(dto!);
    }

    // ---------- Queries ----------

    public async Task<AppointmentDto?> GetForCustomerAsync(string customerId, int appointmentId)
    {
        var appointment = await WithDetails()
            .FirstOrDefaultAsync(a => a.AppointmentId == appointmentId && a.CustomerId == customerId);
        return appointment == null ? null : ToDto(appointment);
    }

    public async Task<IReadOnlyList<AppointmentDto>> GetCustomerAppointmentsAsync(string customerId, bool upcomingOnly)
    {
        var query = WithDetails().Where(a => a.CustomerId == customerId);
        query = upcomingOnly
            ? query.Where(a => ActiveStatuses.Contains(a.Status))
            : query.Where(a => !ActiveStatuses.Contains(a.Status));

        var rows = await query.ToListAsync();
        var ordered = upcomingOnly
            ? rows.OrderBy(a => a.AppointmentDate).ThenBy(a => a.AppointmentTime)
            : rows.OrderByDescending(a => a.AppointmentDate).ThenByDescending(a => a.AppointmentTime);
        return ordered.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<AppointmentDto>> GetBranchAppointmentsAsync(ActingUser actor, int branchId, DateOnly date)
    {
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId)) return Array.Empty<AppointmentDto>();

        var rows = await WithDetails().Include(a => a.Customer)
            .Where(a => a.BranchId == branchId && a.AppointmentDate == date)
            .ToListAsync();

        return rows.OrderBy(a => a.AppointmentTime)
            .Select(a =>
            {
                var dto = ToDto(a);
                dto.CustomerName = a.Customer.FullName;
                return dto;
            }).ToList();
    }

    // ---------- Helpers ----------

    private IQueryable<Appointment> WithDetails() =>
        _db.Appointments.AsNoTracking()
            .Include(a => a.Branch).ThenInclude(b => b.Settings)
            .Include(a => a.Service)
            .Include(a => a.Ticket);

    private AppointmentDto ToDto(Appointment a)
    {
        var settings = a.Branch.Settings ?? new BranchSettings();
        var minutesToStart = (a.StartLocal - _clock.LocalNow).TotalMinutes;
        var upcoming = a.Status == AppointmentStatus.Confirmed;

        return new AppointmentDto
        {
            AppointmentId = a.AppointmentId,
            BookingReference = a.BookingReference,
            BranchId = a.BranchId,
            BranchName = a.Branch.BranchName,
            ServiceId = a.ServiceId,
            ServiceName = a.Service.ServiceName,
            Date = a.AppointmentDate.ToString("yyyy-MM-dd"),
            Time = a.AppointmentTime.ToString("HH:mm"),
            DurationMinutes = a.DurationMinutes,
            Status = a.Status.ToString(),
            TicketId = a.Ticket?.QueueTicketId,
            TicketNumber = a.Ticket?.TicketNumber,
            QueueStatus = a.Ticket?.QueueStatus.ToString(),
            CanCancel = upcoming && minutesToStart >= settings.CancelCutoffMinutes,
            CanReschedule = upcoming && minutesToStart >= settings.CancelCutoffMinutes,
            CanCheckIn = upcoming && a.AppointmentDate == _clock.Today &&
                         CheckInWindow.Evaluate(a.StartLocal, _clock.LocalNow, settings.CheckInOpensMinutesBefore, settings.CheckInClosesMinutesAfter) == CheckInWindowState.Open
        };
    }

    private async Task<bool> CustomerHasOverlapAsync(string customerId, DateOnly date, TimeOnly time, int duration, int? excludeId)
    {
        var mine = await _db.Appointments.AsNoTracking()
            .Where(a => a.CustomerId == customerId && a.AppointmentDate == date &&
                        a.AppointmentId != (excludeId ?? 0) && ActiveStatuses.Contains(a.Status))
            .Select(a => new { a.AppointmentTime, a.DurationMinutes })
            .ToListAsync();

        return mine.Any(m => SlotCalculator.Overlaps(m.AppointmentTime, m.DurationMinutes, time, duration));
    }

    private async Task<string> NewUniqueReferenceAsync()
    {
        for (var i = 0; i < 10; i++)
        {
            var candidate = NewReference();
            if (!await _db.Appointments.AnyAsync(a => a.BookingReference == candidate)) return candidate;
        }

        throw new InvalidOperationException("Could not generate a unique booking reference.");
    }

    private static string NewReference()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        var sb = new StringBuilder("QF-");
        foreach (var b in bytes) sb.Append(alphabet[b % alphabet.Length]);
        return sb.ToString();
    }

    private static string LockKey(int branchId, DateOnly date) => $"{branchId}:{date:yyyy-MM-dd}";
}
