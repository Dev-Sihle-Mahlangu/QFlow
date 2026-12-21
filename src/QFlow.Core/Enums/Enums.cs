namespace QFlow.Core.Enums;

public enum AppointmentStatus
{
    Booked,
    Confirmed,
    CheckedIn,
    InService,
    Completed,
    Cancelled,
    NoShow
}

public enum QueueStatus
{
    Booked,
    Confirmed,
    CheckedIn,
    Waiting,
    Called,
    InService,
    Completed,
    Cancelled,
    NoShow
}

public enum CounterStatus
{
    Available,
    Busy,
    Offline,
    Closed
}

public enum NotificationType
{
    Booked,
    Rescheduled,
    Cancelled,
    CheckedIn,
    PositionChanged,
    Approaching,
    Delay,
    Called,
    Completed,
    NoShow,
    Info
}
