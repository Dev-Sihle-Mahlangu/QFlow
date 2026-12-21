using System.ComponentModel.DataAnnotations;

namespace QFlow.Core.DTOs;

public class ServiceResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }

    public static ServiceResult Ok() => new() { Success = true };
    public static ServiceResult Fail(string error) => new() { Error = error };
}

public class ServiceResult<T> : ServiceResult
{
    public T? Data { get; init; }

    public static ServiceResult<T> Ok(T data) => new() { Success = true, Data = data };
    public new static ServiceResult<T> Fail(string error) => new() { Error = error };
}

/// <summary>The signed-in user performing an action. Built from claims in the web layer.</summary>
public record ActingUser(string Id, int? BranchId, bool IsAdmin, bool IsManager);

public static class DateParsing
{
    public static bool TryParse(string? date, string? time, out DateOnly d, out TimeOnly t)
    {
        d = default;
        t = default;
        return DateOnly.TryParseExact(date, "yyyy-MM-dd", out d) && TimeOnly.TryParseExact(time, "HH:mm", out t);
    }
}

public class BookingRequest
{
    [Range(1, int.MaxValue)]
    public int BranchId { get; set; }

    [Range(1, int.MaxValue)]
    public int ServiceId { get; set; }

    /// <summary>yyyy-MM-dd</summary>
    [Required]
    public string Date { get; set; } = string.Empty;

    /// <summary>HH:mm</summary>
    [Required]
    public string Time { get; set; } = string.Empty;
}

public class RescheduleRequest
{
    [Required]
    public string Date { get; set; } = string.Empty;

    [Required]
    public string Time { get; set; } = string.Empty;
}

public record SlotDto(string Time, int Remaining);

public class AppointmentDto
{
    public int AppointmentId { get; set; }
    public string BookingReference { get; set; } = string.Empty;
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public int ServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string Date { get; set; } = string.Empty;
    public string Time { get; set; } = string.Empty;
    public int DurationMinutes { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? CustomerName { get; set; }
    public int? TicketId { get; set; }
    public string? TicketNumber { get; set; }
    public string? QueueStatus { get; set; }
    public bool CanCancel { get; set; }
    public bool CanReschedule { get; set; }
    public bool CanCheckIn { get; set; }
}

public class CheckInResultDto
{
    public string TicketNumber { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

/// <summary>Everything the live customer tracker shows. All times are branch-local strings.</summary>
public class TrackerDto
{
    public int TicketId { get; set; }
    public int AppointmentId { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public string TicketNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string ScheduledTime { get; set; } = string.Empty;
    public int CustomersAhead { get; set; }
    public List<string> NowServing { get; set; } = new();
    public string? CounterNumber { get; set; }
    public int? EstimatedWaitMinutes { get; set; }
    public string? EstimatedServiceTime { get; set; }
    public string? RecommendedArrival { get; set; }
    public string ArrivalMessage { get; set; } = string.Empty;
    public int BranchDelayMinutes { get; set; }
    public bool NoCountersAvailable { get; set; }
    public bool CanCheckIn { get; set; }
    public bool IsFinished { get; set; }
    public string LastUpdated { get; set; } = string.Empty;
}

public class QueueItemDto
{
    public int TicketId { get; set; }
    public int AppointmentId { get; set; }
    public string TicketNumber { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string ScheduledTime { get; set; } = string.Empty;
    public string? CheckInTime { get; set; }
    public int? WaitingMinutes { get; set; }
    public string? CounterNumber { get; set; }

    /// <summary>Only populated for staff views. Never sent to public displays.</summary>
    public string? CustomerName { get; set; }
}

public class DisplayCallDto
{
    public string TicketNumber { get; set; } = string.Empty;
    public int CounterNumber { get; set; }
}

/// <summary>Privacy-safe snapshot for branch TVs. Contains no customer data.</summary>
public class DisplayDto
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public List<DisplayCallDto> NowCalling { get; set; } = new();
    public List<DisplayCallDto> Recent { get; set; } = new();
    public int WaitingCount { get; set; }
    public int ActiveCounters { get; set; }
    public int? AverageWaitMinutes { get; set; }
    public string UpdatedAt { get; set; } = string.Empty;
}

public class NotificationDto
{
    public int NotificationId { get; set; }
    public string Message { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
    public int? AppointmentId { get; set; }
}

public class AnalyticsFilter
{
    public int? BranchId { get; set; }
    public int? ServiceId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
}

public class ChartPoint
{
    public string Label { get; set; } = string.Empty;
    public double Value { get; set; }
}

public class DashboardDto
{
    public int TotalToday { get; set; }
    public int WaitingNow { get; set; }
    public int InServiceNow { get; set; }
    public int CompletedToday { get; set; }
    public int CancelledToday { get; set; }
    public int NoShowToday { get; set; }
    public double AverageWaitMinutes { get; set; }
    public double AverageServiceMinutes { get; set; }
    public int ActiveCounters { get; set; }
    public int DailyCapacity { get; set; }
    public double CompletionRatePercent { get; set; }

    public List<ChartPoint> DailyVolume { get; set; } = new();
    public List<ChartPoint> WeeklyTrend { get; set; } = new();
    public List<ChartPoint> AverageWaitByDay { get; set; } = new();
    public List<ChartPoint> ServicePopularity { get; set; } = new();
    public List<ChartPoint> PeakHours { get; set; } = new();
    public List<ChartPoint> CounterUtilization { get; set; } = new();
    public List<ChartPoint> StatusDistribution { get; set; } = new();
}

public class AgentStatsDto
{
    public int ServedToday { get; set; }
    public int NoShowsToday { get; set; }
    public double AverageServiceMinutes { get; set; }
}

public class CatalogueServiceDto
{
    public int ServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int DurationMinutes { get; set; }
}

public class CatalogueBranchDto
{
    public int BranchId { get; set; }
    public int OrganisationId { get; set; }
    public string OrganisationName { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Province { get; set; } = string.Empty;
    public List<string> Hours { get; set; } = new();
    public List<CatalogueServiceDto> Services { get; set; } = new();
}
