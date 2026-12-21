using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>Branch-level configuration: services, counters, operating hours, closures and employees.</summary>
public class BranchManagementService : IBranchService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly IActivityLogService _log;
    private readonly IQueueQueryService _queries;
    private readonly INotificationService _notifications;
    private readonly IQueueEvents _events;

    public BranchManagementService(ApplicationDbContext db, IClock clock, IActivityLogService log,
        IQueueQueryService queries, INotificationService notifications, IQueueEvents events)
    {
        _db = db;
        _clock = clock;
        _log = log;
        _queries = queries;
        _notifications = notifications;
        _events = events;
    }

    private static bool CanManage(ActingUser actor, int branchId) =>
        (actor.IsAdmin || actor.IsManager) && Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId);

    // ---------- Branches ----------

    public async Task<List<Branch>> GetBranchesAsync(ActingUser actor)
    {
        var query = _db.Branches.AsNoTracking().Include(b => b.Organisation).AsQueryable();
        if (!actor.IsAdmin)
        {
            query = query.Where(b => b.BranchId == actor.BranchId);
        }

        return await query.OrderBy(b => b.Organisation.OrganisationName).ThenBy(b => b.BranchName).ToListAsync();
    }

    public async Task<Branch?> GetBranchAsync(ActingUser actor, int branchId)
    {
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId)) return null;
        return await _db.Branches.AsNoTracking().Include(b => b.Organisation).FirstOrDefaultAsync(b => b.BranchId == branchId);
    }

    // ---------- Branch services ----------

    public async Task<List<BranchServiceRow>> GetBranchServicesAsync(ActingUser actor, int branchId)
    {
        if (!CanManage(actor, branchId)) return new List<BranchServiceRow>();

        var services = await _db.Services.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.ServiceName).ToListAsync();
        var configured = await _db.BranchServices.AsNoTracking().Where(x => x.BranchId == branchId).ToListAsync();

        return services.Select(s =>
        {
            var row = configured.FirstOrDefault(c => c.ServiceId == s.ServiceId);
            return new BranchServiceRow
            {
                ServiceId = s.ServiceId,
                ServiceName = s.ServiceName,
                IsOffered = row != null,
                DurationMinutes = row?.DurationMinutes ?? s.DefaultDurationMinutes,
                DailyCapacity = row?.DailyCapacity ?? 0,
                IsActive = row?.IsActive ?? false
            };
        }).ToList();
    }

    public async Task<ServiceResult> SaveBranchServiceAsync(ActingUser actor, int branchId, int serviceId, int durationMinutes, int dailyCapacity, bool isActive)
    {
        if (!CanManage(actor, branchId)) return ServiceResult.Fail("You do not have access to this branch.");
        if (durationMinutes is < 1 or > 480) return ServiceResult.Fail("Duration must be between 1 and 480 minutes.");
        if (dailyCapacity is < 0 or > 5000) return ServiceResult.Fail("Daily capacity must be between 0 (unlimited) and 5000.");
        if (!await _db.Services.AnyAsync(s => s.ServiceId == serviceId && s.IsActive)) return ServiceResult.Fail("Service not found.");

        var row = await _db.BranchServices.FirstOrDefaultAsync(x => x.BranchId == branchId && x.ServiceId == serviceId);
        if (row == null)
        {
            row = new BranchService { BranchId = branchId, ServiceId = serviceId };
            _db.BranchServices.Add(row);
        }

        row.DurationMinutes = durationMinutes;
        row.DailyCapacity = dailyCapacity;
        row.IsActive = isActive;
        await _db.SaveChangesAsync();

        await _log.LogAsync(actor.Id, "Updated branch service", nameof(BranchService), $"{branchId}:{serviceId}",
            $"duration={durationMinutes}, capacity={dailyCapacity}, active={isActive}");
        await _events.OnQueueChangedAsync(branchId, _clock.Today);
        return ServiceResult.Ok();
    }

    // ---------- Counters ----------

    public async Task<List<ServiceCounter>> GetCountersAsync(ActingUser actor, int branchId)
    {
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId)) return new List<ServiceCounter>();
        return await _db.ServiceCounters.AsNoTracking()
            .Include(c => c.AssignedAgent).Include(c => c.Services).ThenInclude(s => s.Service)
            .Where(c => c.BranchId == branchId).OrderBy(c => c.CounterNumber).ToListAsync();
    }

    public async Task<ServiceCounter?> GetCounterAsync(ActingUser actor, int counterId)
    {
        var counter = await _db.ServiceCounters.AsNoTracking()
            .Include(c => c.AssignedAgent).Include(c => c.Services)
            .FirstOrDefaultAsync(c => c.CounterId == counterId);
        if (counter == null || !Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, counter.BranchId)) return null;
        return counter;
    }

    public async Task<ServiceResult> SaveCounterAsync(ActingUser actor, int branchId, int? counterId, int counterNumber, string? agentId, IEnumerable<int> serviceIds)
    {
        if (!CanManage(actor, branchId)) return ServiceResult.Fail("You do not have access to this branch.");
        if (counterNumber is < 1 or > 99) return ServiceResult.Fail("Counter number must be between 1 and 99.");

        var wanted = serviceIds.Distinct().ToList();
        var offered = await _db.BranchServices.Where(x => x.BranchId == branchId && x.IsActive).Select(x => x.ServiceId).ToListAsync();
        if (wanted.Any(id => !offered.Contains(id))) return ServiceResult.Fail("One or more selected services are not offered at this branch.");

        if (await _db.ServiceCounters.AnyAsync(c => c.BranchId == branchId && c.CounterNumber == counterNumber && c.CounterId != (counterId ?? 0)))
        {
            return ServiceResult.Fail($"Counter {counterNumber} already exists at this branch.");
        }

        if (!string.IsNullOrEmpty(agentId))
        {
            var validAgent = await _db.Users.AnyAsync(u => u.Id == agentId && u.BranchId == branchId && u.IsActive);
            if (!validAgent) return ServiceResult.Fail("The selected employee does not work at this branch.");

            var taken = await _db.ServiceCounters.AnyAsync(c => c.AssignedAgentId == agentId && c.CounterId != (counterId ?? 0));
            if (taken) return ServiceResult.Fail("That employee is already assigned to another counter.");
        }

        ServiceCounter counter;
        if (counterId.HasValue)
        {
            counter = await _db.ServiceCounters.Include(c => c.Services)
                .FirstOrDefaultAsync(c => c.CounterId == counterId.Value && c.BranchId == branchId)
                ?? throw new InvalidOperationException("Counter not found.");
        }
        else
        {
            counter = new ServiceCounter { BranchId = branchId, Status = CounterStatus.Offline };
            _db.ServiceCounters.Add(counter);
        }

        counter.CounterNumber = counterNumber;
        counter.AssignedAgentId = string.IsNullOrEmpty(agentId) ? null : agentId;

        _db.CounterServices.RemoveRange(counter.Services.ToList());
        foreach (var id in wanted)
        {
            _db.CounterServices.Add(new CounterService { Counter = counter, ServiceId = id });
        }

        await _db.SaveChangesAsync();
        await _log.LogAsync(actor.Id, counterId.HasValue ? "Updated counter" : "Created counter", nameof(ServiceCounter), counter.CounterId.ToString());
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetCounterStatusAsync(ActingUser actor, int counterId, CounterStatus status)
    {
        var counter = await _db.ServiceCounters.AsNoTracking().FirstOrDefaultAsync(c => c.CounterId == counterId);
        if (counter == null) return ServiceResult.Fail("Counter not found.");

        var isOwnAgent = counter.AssignedAgentId == actor.Id;
        if (!CanManage(actor, counter.BranchId) && !isOwnAgent) return ServiceResult.Fail("You do not have access to this counter.");
        if (isOwnAgent && !actor.IsManager && !actor.IsAdmin && status is CounterStatus.Closed)
        {
            return ServiceResult.Fail("Only a branch manager can close a counter.");
        }

        if (status == CounterStatus.Busy) return ServiceResult.Fail("A counter becomes busy automatically when a customer is called.");

        var today = _clock.Today;
        var onCounter = _db.QueueTickets.Where(t => t.CounterId == counterId && t.QueueDate == today);

        if (status is CounterStatus.Offline or CounterStatus.Closed)
        {
            if (await onCounter.AnyAsync(t => t.QueueStatus == QueueStatus.InService))
            {
                return ServiceResult.Fail("Finish the current service before taking this counter offline.");
            }

            // A customer who was called but has not started is returned to the front of the line.
            await onCounter.Where(t => t.QueueStatus == QueueStatus.Called)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.QueueStatus, QueueStatus.Waiting)
                    .SetProperty(t => t.CounterId, (int?)null)
                    .SetProperty(t => t.CalledTime, (DateTime?)null));
        }
        else if (status == CounterStatus.Available && counter.Status == CounterStatus.Busy &&
                 await onCounter.AnyAsync(t => t.QueueStatus == QueueStatus.Called || t.QueueStatus == QueueStatus.InService))
        {
            return ServiceResult.Fail("This counter is serving a customer.");
        }

        await _db.ServiceCounters.Where(c => c.CounterId == counterId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, status));

        await _log.LogAsync(actor.Id, $"Counter set to {status}", nameof(ServiceCounter), counterId.ToString());
        await _events.OnQueueChangedAsync(counter.BranchId, today);
        return ServiceResult.Ok();
    }

    // ---------- Hours and settings ----------

    public async Task<List<BranchOperatingHours>> GetHoursAsync(ActingUser actor, int branchId)
    {
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId)) return new List<BranchOperatingHours>();

        var existing = await _db.BranchOperatingHours.AsNoTracking().Where(h => h.BranchId == branchId).ToListAsync();
        var order = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };

        return order.Select(day => existing.FirstOrDefault(h => h.DayOfWeek == day) ?? new BranchOperatingHours
        {
            BranchId = branchId,
            DayOfWeek = day,
            OpeningTime = new TimeOnly(8, 0),
            ClosingTime = new TimeOnly(16, 0),
            IsClosed = day == DayOfWeek.Sunday
        }).ToList();
    }

    public async Task<BranchSettings> GetSettingsAsync(ActingUser actor, int branchId)
    {
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId)) return new BranchSettings { BranchId = branchId };
        return await _db.BranchSettings.AsNoTracking().FirstOrDefaultAsync(s => s.BranchId == branchId)
               ?? new BranchSettings { BranchId = branchId };
    }

    public async Task<ServiceResult> SaveHoursAsync(ActingUser actor, int branchId, List<BranchOperatingHours> hours, BranchSettings settings)
    {
        if (!CanManage(actor, branchId)) return ServiceResult.Fail("You do not have access to this branch.");

        foreach (var h in hours)
        {
            if (!h.IsClosed && h.ClosingTime <= h.OpeningTime)
            {
                return ServiceResult.Fail($"{h.DayOfWeek}: closing time must be after opening time.");
            }
        }

        if (settings.SlotIntervalMinutes is < 5 or > 120) return ServiceResult.Fail("Slot interval must be between 5 and 120 minutes.");
        if (settings.ArrivalBufferMinutes is < 0 or > 120) return ServiceResult.Fail("Arrival buffer must be between 0 and 120 minutes.");
        if (settings.CheckInOpensMinutesBefore is < 0 or > 480) return ServiceResult.Fail("Check-in opening must be between 0 and 480 minutes before the appointment.");
        if (settings.CheckInClosesMinutesAfter is < 0 or > 480) return ServiceResult.Fail("Check-in closing must be between 0 and 480 minutes after the appointment.");
        if (settings.NoShowGraceMinutes is < 0 or > 240) return ServiceResult.Fail("No-show grace period must be between 0 and 240 minutes.");
        if (settings.CancelCutoffMinutes is < 0 or > 1440) return ServiceResult.Fail("Cancellation cut-off must be between 0 and 1440 minutes.");
        if (settings.MaxAdvanceBookingDays is < 1 or > 180) return ServiceResult.Fail("Advance booking limit must be between 1 and 180 days.");

        var existingHours = await _db.BranchOperatingHours.Where(h => h.BranchId == branchId).ToListAsync();
        foreach (var h in hours)
        {
            var row = existingHours.FirstOrDefault(x => x.DayOfWeek == h.DayOfWeek);
            if (row == null)
            {
                row = new BranchOperatingHours { BranchId = branchId, DayOfWeek = h.DayOfWeek };
                _db.BranchOperatingHours.Add(row);
            }

            row.IsClosed = h.IsClosed;
            row.OpeningTime = h.OpeningTime;
            row.ClosingTime = h.ClosingTime;
        }

        var row2 = await _db.BranchSettings.FirstOrDefaultAsync(s => s.BranchId == branchId);
        if (row2 == null)
        {
            row2 = new BranchSettings { BranchId = branchId };
            _db.BranchSettings.Add(row2);
        }

        row2.ArrivalBufferMinutes = settings.ArrivalBufferMinutes;
        row2.CheckInOpensMinutesBefore = settings.CheckInOpensMinutesBefore;
        row2.CheckInClosesMinutesAfter = settings.CheckInClosesMinutesAfter;
        row2.NoShowGraceMinutes = settings.NoShowGraceMinutes;
        row2.CancelCutoffMinutes = settings.CancelCutoffMinutes;
        row2.MaxAdvanceBookingDays = settings.MaxAdvanceBookingDays;
        row2.SlotIntervalMinutes = settings.SlotIntervalMinutes;

        await _db.SaveChangesAsync();
        await _log.LogAsync(actor.Id, "Updated operating hours and booking rules", nameof(Branch), branchId.ToString());
        return ServiceResult.Ok();
    }

    // ---------- Closures ----------

    public async Task<List<BranchClosure>> GetClosuresAsync(ActingUser actor, int branchId)
    {
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, branchId)) return new List<BranchClosure>();
        var from = _clock.LocalNow.AddDays(-1);
        return await _db.BranchClosures.AsNoTracking()
            .Where(c => c.BranchId == branchId && c.EndDateTime >= from)
            .OrderBy(c => c.StartDateTime).ToListAsync();
    }

    public async Task<ServiceResult> AddClosureAsync(ActingUser actor, int branchId, DateTime startLocal, DateTime endLocal, string reason)
    {
        if (!CanManage(actor, branchId)) return ServiceResult.Fail("You do not have access to this branch.");
        if (endLocal <= startLocal) return ServiceResult.Fail("The closure must end after it starts.");
        if (endLocal < _clock.LocalNow) return ServiceResult.Fail("The closure period is already in the past.");
        if (string.IsNullOrWhiteSpace(reason)) return ServiceResult.Fail("Please provide a reason for the closure.");

        var closure = new BranchClosure
        {
            BranchId = branchId,
            StartDateTime = startLocal,
            EndDateTime = endLocal,
            Reason = reason.Trim().Length > 250 ? reason.Trim()[..250] : reason.Trim()
        };
        _db.BranchClosures.Add(closure);
        await _db.SaveChangesAsync();

        // Tell customers whose appointments fall inside the closure.
        var startDate = DateOnly.FromDateTime(startLocal);
        var endDate = DateOnly.FromDateTime(endLocal);
        var candidates = await _db.Appointments.AsNoTracking()
            .Where(a => a.BranchId == branchId && a.AppointmentDate >= startDate && a.AppointmentDate <= endDate &&
                        (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.Booked))
            .ToListAsync();

        foreach (var a in candidates)
        {
            var start = a.StartLocal;
            if (start < endLocal && startLocal < start.AddMinutes(a.DurationMinutes))
            {
                await _notifications.NotifyAsync(a.CustomerId, NotificationType.Info,
                    $"The branch will be temporarily closed ({closure.Reason}). Please reschedule your appointment on {a.AppointmentDate:ddd d MMM} at {a.AppointmentTime:HH:mm}.",
                    $"closure:{closure.BranchClosureId}:{a.AppointmentId}", a.AppointmentId);
            }
        }

        await _log.LogAsync(actor.Id, "Added branch closure", nameof(BranchClosure), closure.BranchClosureId.ToString(), closure.Reason);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RemoveClosureAsync(ActingUser actor, int closureId)
    {
        var closure = await _db.BranchClosures.FirstOrDefaultAsync(c => c.BranchClosureId == closureId);
        if (closure == null || !CanManage(actor, closure.BranchId)) return ServiceResult.Fail("Closure not found.");

        _db.BranchClosures.Remove(closure);
        await _db.SaveChangesAsync();
        await _log.LogAsync(actor.Id, "Removed branch closure", nameof(BranchClosure), closureId.ToString());
        return ServiceResult.Ok();
    }

    // ---------- Employees ----------

    public async Task<List<ApplicationUser>> GetEmployeesAsync(ActingUser actor, int branchId)
    {
        if (!CanManage(actor, branchId)) return new List<ApplicationUser>();
        return await _db.Users.AsNoTracking().Where(u => u.BranchId == branchId)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName).ToListAsync();
    }

    public async Task<List<EmployeeWorkload>> GetWorkloadsAsync(ActingUser actor, int branchId, DateOnly date)
    {
        if (!CanManage(actor, branchId)) return new List<EmployeeWorkload>();

        var counters = await _db.ServiceCounters.AsNoTracking()
            .Include(c => c.AssignedAgent)
            .Where(c => c.BranchId == branchId && c.AssignedAgentId != null)
            .OrderBy(c => c.CounterNumber).ToListAsync();

        var result = new List<EmployeeWorkload>();
        foreach (var c in counters)
        {
            var stats = await _queries.GetAgentStatsAsync(c.AssignedAgentId!, date);
            result.Add(new EmployeeWorkload
            {
                AgentId = c.AssignedAgentId!,
                AgentName = c.AssignedAgent!.FullName,
                CounterNumber = c.CounterNumber.ToString(),
                Served = stats.ServedToday,
                NoShows = stats.NoShowsToday,
                AverageServiceMinutes = stats.AverageServiceMinutes
            });
        }

        return result;
    }
}
