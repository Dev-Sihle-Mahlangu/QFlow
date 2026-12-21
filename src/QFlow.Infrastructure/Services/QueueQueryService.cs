using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>Read-only queue queries shared by the queue engine, trackers, agent screens and public displays.</summary>
public class QueueQueryService : IQueueQueryService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;

    public QueueQueryService(ApplicationDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<List<QueueCandidate>> GetWaitingOrderedAsync(int branchId, DateOnly date)
    {
        var rows = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.BranchId == branchId && t.QueueDate == date && t.QueueStatus == QueueStatus.Waiting)
            .Select(t => new
            {
                t.QueueTicketId,
                t.ServiceId,
                t.CheckInTime,
                t.Appointment.AppointmentDate,
                t.Appointment.AppointmentTime
            })
            .ToListAsync();

        var candidates = rows.Select(r => new QueueCandidate(
            r.QueueTicketId,
            r.ServiceId,
            _clock.ToUtc(r.AppointmentDate.ToDateTime(r.AppointmentTime)),
            r.CheckInTime));

        return QueueOrdering.Sort(candidates);
    }

    public async Task<List<QueueItemDto>> GetBranchQueueAsync(int branchId, DateOnly date)
    {
        var rows = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.BranchId == branchId && t.QueueDate == date)
            .Select(t => new
            {
                t.QueueTicketId,
                t.AppointmentId,
                t.TicketNumber,
                ServiceName = t.Service.ServiceName,
                t.QueueStatus,
                t.Appointment.AppointmentDate,
                t.Appointment.AppointmentTime,
                t.CheckInTime,
                CounterNumber = (int?)t.Counter!.CounterNumber,
                First = t.Appointment.Customer.FirstName,
                Last = t.Appointment.Customer.LastName
            })
            .ToListAsync();

        var ordered = await GetWaitingOrderedAsync(branchId, date);
        var position = ordered.Select((c, i) => new { c.TicketId, Index = i }).ToDictionary(x => x.TicketId, x => x.Index);
        var now = _clock.UtcNow;

        int Group(QueueStatus s) => s switch
        {
            QueueStatus.Called or QueueStatus.InService => 0,
            QueueStatus.Waiting => 1,
            QueueStatus.Confirmed or QueueStatus.CheckedIn or QueueStatus.Booked => 2,
            _ => 3
        };

        return rows
            .OrderBy(r => Group(r.QueueStatus))
            .ThenBy(r => position.TryGetValue(r.QueueTicketId, out var i) ? i : int.MaxValue)
            .ThenBy(r => r.AppointmentDate)
            .ThenBy(r => r.AppointmentTime)
            .Select(r => new QueueItemDto
            {
                TicketId = r.QueueTicketId,
                AppointmentId = r.AppointmentId,
                TicketNumber = r.TicketNumber,
                ServiceName = r.ServiceName,
                Status = r.QueueStatus.ToString(),
                ScheduledTime = r.AppointmentTime.ToString("HH:mm"),
                CheckInTime = r.CheckInTime.HasValue ? _clock.ToLocal(r.CheckInTime.Value).ToString("HH:mm") : null,
                WaitingMinutes = r.QueueStatus == QueueStatus.Waiting && r.CheckInTime.HasValue
                    ? (int)Math.Max(0, (now - r.CheckInTime.Value).TotalMinutes)
                    : null,
                CounterNumber = r.CounterNumber?.ToString(),
                CustomerName = $"{r.First} {r.Last}".Trim()
            })
            .ToList();
    }

    public async Task<DisplayDto?> GetDisplayAsync(int branchId)
    {
        var branch = await _db.Branches.AsNoTracking()
            .Where(b => b.BranchId == branchId && b.IsActive)
            .Select(b => new { b.BranchId, b.BranchName })
            .FirstOrDefaultAsync();
        if (branch == null) return null;

        var today = _clock.Today;

        var calling = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.BranchId == branchId && t.QueueDate == today &&
                        (t.QueueStatus == QueueStatus.Called || t.QueueStatus == QueueStatus.InService) && t.CounterId != null)
            .OrderByDescending(t => t.CalledTime)
            .Select(t => new DisplayCallDto { TicketNumber = t.TicketNumber, CounterNumber = t.Counter!.CounterNumber })
            .ToListAsync();

        var recent = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.BranchId == branchId && t.QueueDate == today && t.CalledTime != null && t.CounterId != null &&
                        (t.QueueStatus == QueueStatus.Completed || t.QueueStatus == QueueStatus.NoShow))
            .OrderByDescending(t => t.CalledTime)
            .Take(6)
            .Select(t => new DisplayCallDto { TicketNumber = t.TicketNumber, CounterNumber = t.Counter!.CounterNumber })
            .ToListAsync();

        var waiting = await _db.QueueTickets.CountAsync(t => t.BranchId == branchId && t.QueueDate == today && t.QueueStatus == QueueStatus.Waiting);
        var counters = await _db.ServiceCounters.CountAsync(c => c.BranchId == branchId &&
                        (c.Status == CounterStatus.Available || c.Status == CounterStatus.Busy));

        var waits = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.BranchId == branchId && t.QueueDate == today && t.QueueStatus == QueueStatus.Completed &&
                        t.CheckInTime != null && t.ServiceStartTime != null)
            .Select(t => new { Check = t.CheckInTime!.Value, Start = t.ServiceStartTime!.Value })
            .ToListAsync();

        return new DisplayDto
        {
            BranchId = branch.BranchId,
            BranchName = branch.BranchName,
            NowCalling = calling,
            Recent = recent,
            WaitingCount = waiting,
            ActiveCounters = counters,
            AverageWaitMinutes = waits.Count > 0 ? (int)Math.Round(waits.Average(w => (w.Start - w.Check).TotalMinutes)) : null,
            UpdatedAt = _clock.LocalNow.ToString("HH:mm:ss")
        };
    }

    public async Task<AgentStatsDto> GetAgentStatsAsync(string agentId, DateOnly date)
    {
        var rows = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueDate == date && t.Counter!.AssignedAgentId == agentId &&
                        (t.QueueStatus == QueueStatus.Completed || t.QueueStatus == QueueStatus.NoShow))
            .Select(t => new { t.QueueStatus, t.ServiceStartTime, t.ServiceEndTime })
            .ToListAsync();

        var durations = rows
            .Where(r => r.QueueStatus == QueueStatus.Completed && r.ServiceStartTime != null && r.ServiceEndTime != null)
            .Select(r => (r.ServiceEndTime!.Value - r.ServiceStartTime!.Value).TotalMinutes)
            .ToList();

        return new AgentStatsDto
        {
            ServedToday = rows.Count(r => r.QueueStatus == QueueStatus.Completed),
            NoShowsToday = rows.Count(r => r.QueueStatus == QueueStatus.NoShow),
            AverageServiceMinutes = durations.Count > 0 ? Math.Round(durations.Average(), 1) : 0
        };
    }

    public async Task<List<QueueItemDto>> GetAgentHistoryAsync(string agentId, int days)
    {
        var since = _clock.Today.AddDays(-days);
        var rows = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueDate >= since && t.Counter!.AssignedAgentId == agentId &&
                        (t.QueueStatus == QueueStatus.Completed || t.QueueStatus == QueueStatus.NoShow))
            .OrderByDescending(t => t.QueueDate).ThenByDescending(t => t.ServiceEndTime)
            .Take(200)
            .Select(t => new
            {
                t.QueueTicketId,
                t.AppointmentId,
                t.TicketNumber,
                ServiceName = t.Service.ServiceName,
                t.QueueStatus,
                t.QueueDate,
                t.Appointment.AppointmentTime,
                t.ServiceStartTime,
                t.ServiceEndTime,
                First = t.Appointment.Customer.FirstName,
                Last = t.Appointment.Customer.LastName
            })
            .ToListAsync();

        return rows.Select(r => new QueueItemDto
        {
            TicketId = r.QueueTicketId,
            AppointmentId = r.AppointmentId,
            TicketNumber = r.TicketNumber,
            ServiceName = r.ServiceName,
            Status = r.QueueStatus.ToString(),
            ScheduledTime = $"{r.QueueDate:dd MMM} {r.AppointmentTime:HH:mm}",
            WaitingMinutes = r.ServiceStartTime.HasValue && r.ServiceEndTime.HasValue
                ? (int)Math.Round((r.ServiceEndTime.Value - r.ServiceStartTime.Value).TotalMinutes)
                : null,
            CustomerName = $"{r.First} {r.Last}".Trim()
        }).ToList();
    }
}
