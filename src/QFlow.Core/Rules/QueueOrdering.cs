namespace QFlow.Core.Rules;

/// <summary>A waiting (or hypothetical) ticket, reduced to what ordering needs.</summary>
public record QueueCandidate(int TicketId, int ServiceId, DateTime ScheduledUtc, DateTime? CheckInUtc);

/// <summary>
/// Queue ordering algorithm.
/// 1. Effective time = the later of the scheduled time and the check-in time.
///    Early arrivals wait for their slot; late arrivals do not jump ahead of on-time customers.
/// 2. Ties are broken by check-in time (customers who have not checked in sort last), then ticket id.
/// </summary>
public static class QueueOrdering
{
    public static DateTime EffectiveTime(QueueCandidate c) =>
        c.CheckInUtc.HasValue && c.CheckInUtc.Value > c.ScheduledUtc ? c.CheckInUtc.Value : c.ScheduledUtc;

    public static List<QueueCandidate> Sort(IEnumerable<QueueCandidate> items) =>
        items.OrderBy(EffectiveTime)
             .ThenBy(c => c.CheckInUtc ?? DateTime.MaxValue)
             .ThenBy(c => c.TicketId)
             .ToList();
}
