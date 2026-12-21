namespace QFlow.Core.Interfaces;

/// <summary>
/// Time abstraction so business rules never depend on the real clock in tests.
/// Operational timestamps are stored in UTC; appointment dates and times are branch-local (South Africa, UTC+2, no daylight saving).
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
    DateOnly Today { get; }
    DateTime ToLocal(DateTime utc);
    DateTime ToUtc(DateTime local);
}

public class SystemClock : IClock
{
    public const int OffsetHours = 2;

    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime LocalNow => UtcNow.AddHours(OffsetHours);
    public DateOnly Today => DateOnly.FromDateTime(LocalNow);
    public DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Unspecified).AddHours(OffsetHours);
    public DateTime ToUtc(DateTime local) => DateTime.SpecifyKind(local, DateTimeKind.Unspecified).AddHours(-OffsetHours);
}
