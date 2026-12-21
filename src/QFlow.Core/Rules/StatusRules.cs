using QFlow.Core.Enums;

namespace QFlow.Core.Rules;

/// <summary>Single source of truth for valid queue ticket status transitions.</summary>
public static class QueueStatusRules
{
    private static readonly Dictionary<QueueStatus, QueueStatus[]> Allowed = new()
    {
        [QueueStatus.Booked] = new[] { QueueStatus.Confirmed, QueueStatus.Cancelled },
        [QueueStatus.Confirmed] = new[] { QueueStatus.CheckedIn, QueueStatus.Cancelled, QueueStatus.NoShow },
        [QueueStatus.CheckedIn] = new[] { QueueStatus.Waiting, QueueStatus.Cancelled, QueueStatus.NoShow },
        [QueueStatus.Waiting] = new[] { QueueStatus.Called, QueueStatus.Cancelled, QueueStatus.NoShow },
        [QueueStatus.Called] = new[] { QueueStatus.InService, QueueStatus.Waiting, QueueStatus.NoShow },
        [QueueStatus.InService] = new[] { QueueStatus.Completed },
        [QueueStatus.Completed] = Array.Empty<QueueStatus>(),
        [QueueStatus.Cancelled] = Array.Empty<QueueStatus>(),
        [QueueStatus.NoShow] = Array.Empty<QueueStatus>()
    };

    public static bool CanTransition(QueueStatus from, QueueStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static bool IsTerminal(QueueStatus status) =>
        status is QueueStatus.Completed or QueueStatus.Cancelled or QueueStatus.NoShow;

    /// <summary>Statuses from which a ticket may be marked as a no-show.</summary>
    public static readonly QueueStatus[] NoShowAllowedFrom =
        { QueueStatus.Confirmed, QueueStatus.CheckedIn, QueueStatus.Waiting, QueueStatus.Called };

    /// <summary>Statuses from which staff may cancel.</summary>
    public static readonly QueueStatus[] CancellableFrom =
        { QueueStatus.Booked, QueueStatus.Confirmed, QueueStatus.CheckedIn, QueueStatus.Waiting };
}

public static class AppointmentStatusRules
{
    public static bool IsActive(AppointmentStatus s) =>
        s is AppointmentStatus.Booked or AppointmentStatus.Confirmed or AppointmentStatus.CheckedIn or AppointmentStatus.InService;

    public static bool IsHistory(AppointmentStatus s) => !IsActive(s);

    public static AppointmentStatus FromQueue(QueueStatus s) => s switch
    {
        QueueStatus.Booked => AppointmentStatus.Booked,
        QueueStatus.Confirmed => AppointmentStatus.Confirmed,
        QueueStatus.CheckedIn or QueueStatus.Waiting or QueueStatus.Called => AppointmentStatus.CheckedIn,
        QueueStatus.InService => AppointmentStatus.InService,
        QueueStatus.Completed => AppointmentStatus.Completed,
        QueueStatus.Cancelled => AppointmentStatus.Cancelled,
        _ => AppointmentStatus.NoShow
    };
}
