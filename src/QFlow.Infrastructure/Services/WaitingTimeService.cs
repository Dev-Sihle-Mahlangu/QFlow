using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>
/// Builds live tracker data (position, estimated wait, estimated service time, arrival advice) from real queue data.
/// The maths lives in QFlow.Core.Rules so it can be unit tested; this class gathers the inputs.
/// </summary>
public class WaitingTimeService : IWaitingTimeService
{
    private const int DelayReportThresholdMinutes = 10;

    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly IQueueQueryService _queries;

    public WaitingTimeService(ApplicationDbContext db, IClock clock, IQueueQueryService queries)
    {
        _db = db;
        _clock = clock;
        _queries = queries;
    }

    public async Task<TrackerDto?> GetTrackerAsync(int ticketId)
    {
        var info = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueTicketId == ticketId)
            .Select(t => new { t.BranchId, t.QueueDate })
            .FirstOrDefaultAsync();
        if (info == null) return null;

        var list = await BuildAsync(info.BranchId, info.QueueDate, ticketId);
        return list.FirstOrDefault();
    }

    public Task<List<TrackerDto>> GetBranchTrackersAsync(int branchId, DateOnly date) =>
        BuildAsync(branchId, date, null);

    private class TicketRow
    {
        public int Id { get; set; }
        public int AppointmentId { get; set; }
        public string CustomerId { get; set; } = "";
        public int ServiceId { get; set; }
        public string ServiceName { get; set; } = "";
        public string Number { get; set; } = "";
        public QueueStatus Status { get; set; }
        public DateOnly Date { get; set; }
        public TimeOnly Time { get; set; }
        public int? CounterNumber { get; set; }
    }

    private async Task<List<TrackerDto>> BuildAsync(int branchId, DateOnly date, int? onlyTicketId)
    {
        var result = new List<TrackerDto>();
        var now = _clock.UtcNow;
        var nowLocal = _clock.LocalNow;

        var branch = await _db.Branches.AsNoTracking().Include(b => b.Settings).FirstOrDefaultAsync(b => b.BranchId == branchId);
        if (branch == null) return result;
        var settings = branch.Settings ?? new BranchSettings();

        var query = _db.QueueTickets.AsNoTracking().Where(t => t.BranchId == branchId && t.QueueDate == date);
        query = onlyTicketId.HasValue
            ? query.Where(t => t.QueueTicketId == onlyTicketId.Value)
            : query.Where(t => t.QueueStatus == QueueStatus.Confirmed || t.QueueStatus == QueueStatus.Waiting ||
                               t.QueueStatus == QueueStatus.Called || t.QueueStatus == QueueStatus.InService);

        var tickets = await query.Select(t => new TicketRow
        {
            Id = t.QueueTicketId,
            AppointmentId = t.AppointmentId,
            CustomerId = t.Appointment.CustomerId,
            ServiceId = t.ServiceId,
            ServiceName = t.Service.ServiceName,
            Number = t.TicketNumber,
            Status = t.QueueStatus,
            Date = t.Appointment.AppointmentDate,
            Time = t.Appointment.AppointmentTime,
            CounterNumber = (int?)t.Counter!.CounterNumber
        }).ToListAsync();

        if (tickets.Count == 0) return result;

        var counters = await _db.ServiceCounters.AsNoTracking()
            .Where(c => c.BranchId == branchId).Include(c => c.Services).ToListAsync();

        var active = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.BranchId == branchId && t.QueueDate == date &&
                        (t.QueueStatus == QueueStatus.Called || t.QueueStatus == QueueStatus.InService))
            .Select(t => new { t.TicketNumber, t.ServiceId, t.CounterId, t.ServiceStartTime })
            .ToListAsync();

        var configured = await _db.BranchServices.AsNoTracking()
            .Where(x => x.BranchId == branchId)
            .ToDictionaryAsync(x => x.ServiceId, x => (double)x.DurationMinutes);

        var since = now.AddDays(-30);
        var history = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.BranchId == branchId && t.QueueStatus == QueueStatus.Completed &&
                        t.ServiceStartTime != null && t.ServiceEndTime != null && t.ServiceEndTime >= since)
            .Select(t => new { t.ServiceId, Start = t.ServiceStartTime!.Value, End = t.ServiceEndTime!.Value })
            .ToListAsync();

        var durationByService = new Dictionary<int, double>();
        foreach (var serviceId in configured.Keys.Concat(tickets.Select(t => t.ServiceId)).Distinct())
        {
            var samples = history.Where(h => h.ServiceId == serviceId)
                .Select(h => (h.End - h.Start).TotalMinutes).ToList();
            var fallback = configured.TryGetValue(serviceId, out var c) ? c : 10;
            durationByService[serviceId] = WaitingTimeCalculator.ChooseDuration(fallback, samples);
        }

        double DurationOf(int serviceId) => durationByService.TryGetValue(serviceId, out var d) ? d : 10;

        var ordered = await _queries.GetWaitingOrderedAsync(branchId, date);

        var branchDelay = 0;
        if (ordered.Count > 0)
        {
            var late = (int)Math.Max(0, (now - QueueOrdering.EffectiveTime(ordered[0])).TotalMinutes);
            branchDelay = late >= DelayReportThresholdMinutes ? late : 0;
        }

        var nowServing = active.Select(a => a.TicketNumber).OrderBy(n => n).ToList();

        foreach (var row in tickets)
        {
            var scheduledLocal = row.Date.ToDateTime(row.Time);
            var scheduledUtc = _clock.ToUtc(scheduledLocal);
            var isFinished = QueueStatusRules.IsTerminal(row.Status);

            var dto = new TrackerDto
            {
                TicketId = row.Id,
                AppointmentId = row.AppointmentId,
                CustomerId = row.CustomerId,
                BranchId = branchId,
                BranchName = branch.BranchName,
                ServiceName = row.ServiceName,
                TicketNumber = row.Number,
                Status = row.Status.ToString(),
                ScheduledTime = row.Time.ToString("HH:mm"),
                NowServing = nowServing,
                CounterNumber = row.CounterNumber?.ToString(),
                BranchDelayMinutes = branchDelay,
                IsFinished = isFinished,
                LastUpdated = nowLocal.ToString("HH:mm:ss"),
                CanCheckIn = row.Status == QueueStatus.Confirmed && row.Date == _clock.Today &&
                             CheckInWindow.Evaluate(scheduledLocal, nowLocal, settings.CheckInOpensMinutesBefore, settings.CheckInClosesMinutesAfter) == CheckInWindowState.Open
            };

            if (row.Status is QueueStatus.Confirmed or QueueStatus.Waiting)
            {
                var line = row.Status == QueueStatus.Waiting
                    ? ordered
                    : QueueOrdering.Sort(ordered.Append(new QueueCandidate(row.Id, row.ServiceId, scheduledUtc, null)));

                var serving = counters
                    .Where(c => (c.Status == CounterStatus.Available || c.Status == CounterStatus.Busy) &&
                                c.Services.Any(s => s.ServiceId == row.ServiceId))
                    .ToList();

                var servingIds = serving.Select(c => c.CounterId).ToHashSet();
                var poolServices = serving.SelectMany(c => c.Services.Select(s => s.ServiceId)).ToHashSet();

                var ahead = line.TakeWhile(c => c.TicketId != row.Id)
                    .Where(c => poolServices.Contains(c.ServiceId))
                    .ToList();

                var remaining = active
                    .Where(a => a.CounterId.HasValue && servingIds.Contains(a.CounterId.Value))
                    .Select(a => WaitingTimeCalculator.RemainingMinutes(DurationOf(a.ServiceId), a.ServiceStartTime, now))
                    .ToList();

                var estimate = WaitingTimeCalculator.Calculate(
                    ahead.Select(a => DurationOf(a.ServiceId)), remaining, serving.Count);

                dto.CustomersAhead = ahead.Count;
                dto.NoCountersAvailable = estimate.NoCountersAvailable;
                dto.EstimatedWaitMinutes = estimate.WaitMinutes;

                DateTime? estimatedLocal = null;
                if (estimate.WaitMinutes.HasValue)
                {
                    estimatedLocal = nowLocal.AddMinutes(estimate.WaitMinutes.Value);
                    if (estimatedLocal < scheduledLocal) estimatedLocal = scheduledLocal;
                    dto.EstimatedServiceTime = estimatedLocal.Value.ToString("HH:mm");
                }

                var advice = ArrivalRecommendation.Create(
                    estimatedLocal, nowLocal, settings.ArrivalBufferMinutes,
                    row.Status == QueueStatus.Waiting, estimate.NoCountersAvailable);
                dto.RecommendedArrival = advice.RecommendedArrivalLocal?.ToString("HH:mm");
                dto.ArrivalMessage = advice.Message;
            }
            else
            {
                dto.ArrivalMessage = row.Status switch
                {
                    QueueStatus.Called => $"Your ticket is being called. Please go to Counter {row.CounterNumber}.",
                    QueueStatus.InService => "You are being served now.",
                    QueueStatus.Completed => "Your service is complete. Thank you for using QFlow.",
                    QueueStatus.Cancelled => "This appointment was cancelled.",
                    QueueStatus.NoShow => "This appointment was marked as missed.",
                    _ => string.Empty
                };
                dto.EstimatedWaitMinutes = 0;
            }

            result.Add(dto);
        }

        return result;
    }
}
