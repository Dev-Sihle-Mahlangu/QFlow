using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>All dashboard numbers and charts are calculated from the database. Nothing is hardcoded.</summary>
public class AnalyticsService : IAnalyticsService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;

    public AnalyticsService(ApplicationDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    private class Row
    {
        public DateOnly QueueDate { get; set; }
        public QueueStatus Status { get; set; }
        public string ServiceName { get; set; } = "";
        public string BranchName { get; set; } = "";
        public string TicketNumber { get; set; } = "";
        public TimeOnly Scheduled { get; set; }
        public DateTime? CheckIn { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public int? CounterNumber { get; set; }
        public int? CounterId { get; set; }
    }

    private int? ResolveBranch(ActingUser actor, AnalyticsFilter filter, out bool allowed)
    {
        allowed = true;
        if (actor.IsAdmin) return filter.BranchId;
        if (!actor.IsManager || actor.BranchId == null)
        {
            allowed = false;
            return null;
        }

        return actor.BranchId;
    }

    private IQueryable<Row> RowsQuery(int? branchId, int? serviceId, DateOnly from, DateOnly to)
    {
        var q = _db.QueueTickets.AsNoTracking().Where(t => t.QueueDate >= from && t.QueueDate <= to);
        if (branchId.HasValue) q = q.Where(t => t.BranchId == branchId.Value);
        if (serviceId.HasValue) q = q.Where(t => t.ServiceId == serviceId.Value);

        return q.Select(t => new Row
        {
            QueueDate = t.QueueDate,
            Status = t.QueueStatus,
            ServiceName = t.Service.ServiceName,
            BranchName = t.Branch.BranchName,
            TicketNumber = t.TicketNumber,
            Scheduled = t.Appointment.AppointmentTime,
            CheckIn = t.CheckInTime,
            Start = t.ServiceStartTime,
            End = t.ServiceEndTime,
            CounterNumber = (int?)t.Counter!.CounterNumber,
            CounterId = t.CounterId
        });
    }

    public async Task<DashboardDto> GetDashboardAsync(ActingUser actor, AnalyticsFilter filter)
    {
        var dto = new DashboardDto();
        var branchId = ResolveBranch(actor, filter, out var allowed);
        if (!allowed) return dto;

        var today = _clock.Today;
        var from = filter.From == default ? today.AddDays(-13) : filter.From;
        var to = filter.To == default ? today : filter.To;
        if (to < from) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > 120) from = to.AddDays(-120);

        // ----- Today's KPIs -----
        var todayRows = await RowsQuery(branchId, filter.ServiceId, today, today).ToListAsync();
        dto.TotalToday = todayRows.Count(r => r.Status != QueueStatus.Cancelled);
        dto.WaitingNow = todayRows.Count(r => r.Status == QueueStatus.Waiting);
        dto.InServiceNow = todayRows.Count(r => r.Status is QueueStatus.InService or QueueStatus.Called);
        dto.CompletedToday = todayRows.Count(r => r.Status == QueueStatus.Completed);
        dto.CancelledToday = todayRows.Count(r => r.Status == QueueStatus.Cancelled);
        dto.NoShowToday = todayRows.Count(r => r.Status == QueueStatus.NoShow);

        var counters = _db.ServiceCounters.Where(c => c.Status == CounterStatus.Available || c.Status == CounterStatus.Busy);
        if (branchId.HasValue) counters = counters.Where(c => c.BranchId == branchId.Value);
        dto.ActiveCounters = await counters.CountAsync();

        var capacity = _db.BranchServices.Where(x => x.IsActive && x.DailyCapacity > 0);
        if (branchId.HasValue) capacity = capacity.Where(x => x.BranchId == branchId.Value);
        if (filter.ServiceId.HasValue) capacity = capacity.Where(x => x.ServiceId == filter.ServiceId.Value);
        dto.DailyCapacity = await capacity.SumAsync(x => (int?)x.DailyCapacity) ?? 0;

        // ----- Range analytics -----
        var rows = await RowsQuery(branchId, filter.ServiceId, from, to).ToListAsync();

        var waits = rows.Where(r => r.Status == QueueStatus.Completed && r.CheckIn.HasValue && r.Start.HasValue)
            .Select(r => (r.Start!.Value - r.CheckIn!.Value).TotalMinutes).Where(m => m >= 0).ToList();
        var services = rows.Where(r => r.Status == QueueStatus.Completed && r.Start.HasValue && r.End.HasValue)
            .Select(r => (r.End!.Value - r.Start!.Value).TotalMinutes).Where(m => m >= 0).ToList();

        dto.AverageWaitMinutes = waits.Count > 0 ? Math.Round(waits.Average(), 1) : 0;
        dto.AverageServiceMinutes = services.Count > 0 ? Math.Round(services.Average(), 1) : 0;

        var finishedRows = rows.Where(r => r.QueueDate <= today && r.Status != QueueStatus.Cancelled &&
                                           r.Status is QueueStatus.Completed or QueueStatus.NoShow).ToList();
        dto.CompletionRatePercent = finishedRows.Count > 0
            ? Math.Round(100.0 * finishedRows.Count(r => r.Status == QueueStatus.Completed) / finishedRows.Count, 1)
            : 0;

        var active = rows.Where(r => r.Status != QueueStatus.Cancelled).ToList();

        // Daily volume (fills empty days with zero)
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            dto.DailyVolume.Add(new ChartPoint { Label = d.ToString("dd MMM"), Value = active.Count(r => r.QueueDate == d) });
        }

        // Weekly trend (weeks start on Monday)
        dto.WeeklyTrend = active
            .GroupBy(r => WeekStart(r.QueueDate))
            .OrderBy(g => g.Key)
            .Select(g => new ChartPoint { Label = $"Week of {g.Key:dd MMM}", Value = g.Count() })
            .ToList();

        // Average wait per day
        dto.AverageWaitByDay = rows
            .Where(r => r.Status == QueueStatus.Completed && r.CheckIn.HasValue && r.Start.HasValue)
            .GroupBy(r => r.QueueDate).OrderBy(g => g.Key)
            .Select(g => new ChartPoint
            {
                Label = g.Key.ToString("dd MMM"),
                Value = Math.Round(g.Average(r => (r.Start!.Value - r.CheckIn!.Value).TotalMinutes), 1)
            }).ToList();

        dto.ServicePopularity = active.GroupBy(r => r.ServiceName)
            .OrderByDescending(g => g.Count()).Select(g => new ChartPoint { Label = g.Key, Value = g.Count() }).ToList();

        dto.PeakHours = active.GroupBy(r => r.Scheduled.Hour).OrderBy(g => g.Key)
            .Select(g => new ChartPoint { Label = $"{g.Key:00}:00", Value = g.Count() }).ToList();

        var multiBranch = !branchId.HasValue;
        dto.CounterUtilization = rows
            .Where(r => r.Status == QueueStatus.Completed && r.CounterId.HasValue && r.Start.HasValue && r.End.HasValue)
            .GroupBy(r => new { r.CounterId, r.CounterNumber, r.BranchName })
            .OrderBy(g => g.Key.BranchName).ThenBy(g => g.Key.CounterNumber)
            .Select(g => new ChartPoint
            {
                Label = multiBranch ? $"{g.Key.BranchName} - Counter {g.Key.CounterNumber}" : $"Counter {g.Key.CounterNumber}",
                Value = Math.Round(g.Sum(r => (r.End!.Value - r.Start!.Value).TotalMinutes), 0)
            }).ToList();

        dto.StatusDistribution = rows.GroupBy(r => r.Status)
            .OrderByDescending(g => g.Count()).Select(g => new ChartPoint { Label = g.Key.ToString(), Value = g.Count() }).ToList();

        return dto;
    }

    public async Task<string> ExportCsvAsync(ActingUser actor, AnalyticsFilter filter)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Date,Branch,Ticket,Service,Status,Scheduled,CheckIn,ServiceStart,ServiceEnd,WaitMinutes,ServiceMinutes,Counter");

        var branchId = ResolveBranch(actor, filter, out var allowed);
        if (!allowed) return sb.ToString();

        var today = _clock.Today;
        var from = filter.From == default ? today.AddDays(-13) : filter.From;
        var to = filter.To == default ? today : filter.To;
        if (to < from) (from, to) = (to, from);

        var rows = await RowsQuery(branchId, filter.ServiceId, from, to).ToListAsync();

        foreach (var r in rows.OrderBy(r => r.QueueDate).ThenBy(r => r.Scheduled))
        {
            string Local(DateTime? utc) => utc.HasValue ? _clock.ToLocal(utc.Value).ToString("HH:mm:ss") : "";
            var wait = r.CheckIn.HasValue && r.Start.HasValue ? Math.Round((r.Start.Value - r.CheckIn.Value).TotalMinutes, 1).ToString(CultureInfo.InvariantCulture) : "";
            var service = r.Start.HasValue && r.End.HasValue ? Math.Round((r.End.Value - r.Start.Value).TotalMinutes, 1).ToString(CultureInfo.InvariantCulture) : "";

            sb.AppendLine(string.Join(",",
                Csv(r.QueueDate.ToString("yyyy-MM-dd")), Csv(r.BranchName), Csv(r.TicketNumber), Csv(r.ServiceName),
                Csv(r.Status.ToString()), Csv(r.Scheduled.ToString("HH:mm")), Csv(Local(r.CheckIn)), Csv(Local(r.Start)),
                Csv(Local(r.End)), Csv(wait), Csv(service), Csv(r.CounterNumber?.ToString() ?? "")));
        }

        return sb.ToString();
    }

    private static DateOnly WeekStart(DateOnly date)
    {
        var offset = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-offset);
    }

    /// <summary>Escapes CSV fields and neutralises spreadsheet formula injection.</summary>
    private static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;
        return value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }
}
