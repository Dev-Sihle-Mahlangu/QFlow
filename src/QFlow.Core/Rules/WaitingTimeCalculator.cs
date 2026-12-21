namespace QFlow.Core.Rules;

public record WaitingEstimate(int? WaitMinutes, bool NoCountersAvailable);

/// <summary>
/// Explainable waiting-time estimate:
///   wait = (sum of durations of customers ahead + remaining time of active sessions) / available counters
/// </summary>
public static class WaitingTimeCalculator
{
    public static WaitingEstimate Calculate(
        IEnumerable<double> durationsAheadMinutes,
        IEnumerable<double> remainingActiveMinutes,
        int availableCounters)
    {
        if (availableCounters <= 0)
        {
            return new WaitingEstimate(null, true);
        }

        var workload = durationsAheadMinutes.Sum() + remainingActiveMinutes.Sum();
        var minutes = (int)Math.Ceiling(workload / availableCounters);
        return new WaitingEstimate(Math.Max(0, minutes), false);
    }

    /// <summary>Time left in a running session. A session that overruns counts as zero remaining.</summary>
    public static double RemainingMinutes(double expectedMinutes, DateTime? startedUtc, DateTime nowUtc)
    {
        if (startedUtc == null)
        {
            return expectedMinutes;
        }

        var elapsed = (nowUtc - startedUtc.Value).TotalMinutes;
        return Math.Max(0, expectedMinutes - elapsed);
    }

    /// <summary>Uses historical average when there are enough samples, otherwise the configured duration.</summary>
    public static double ChooseDuration(double configuredMinutes, IReadOnlyCollection<double> historicalMinutes, int minimumSamples = 10)
    {
        if (historicalMinutes.Count < minimumSamples)
        {
            return configuredMinutes;
        }

        var average = historicalMinutes.Average();
        return average > 0 ? average : configuredMinutes;
    }
}
