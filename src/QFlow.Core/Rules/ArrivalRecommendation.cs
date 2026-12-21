namespace QFlow.Core.Rules;

public record ArrivalAdvice(DateTime? RecommendedArrivalLocal, string Message);

/// <summary>Recommended arrival = estimated service time minus a configurable buffer. No travel-time claims.</summary>
public static class ArrivalRecommendation
{
    public static ArrivalAdvice Create(
        DateTime? estimatedServiceLocal,
        DateTime nowLocal,
        int bufferMinutes,
        bool alreadyCheckedIn,
        bool noCountersAvailable)
    {
        if (alreadyCheckedIn)
        {
            return new ArrivalAdvice(null, "You are checked in. Please stay nearby; we will notify you when your ticket is called.");
        }

        if (noCountersAvailable || estimatedServiceLocal == null)
        {
            return new ArrivalAdvice(null, "We cannot estimate your service time right now because no counters are available. We will update you.");
        }

        var recommended = estimatedServiceLocal.Value.AddMinutes(-bufferMinutes);

        if (recommended <= nowLocal)
        {
            return new ArrivalAdvice(recommended,
                $"Please head to the branch now. Your estimated service time is {estimatedServiceLocal.Value:HH:mm}.");
        }

        if ((recommended - nowLocal).TotalMinutes <= 90)
        {
            return new ArrivalAdvice(recommended,
                $"Your appointment is approaching. We recommend arriving at the branch by {recommended:HH:mm}.");
        }

        return new ArrivalAdvice(recommended,
            $"We recommend arriving at the branch by {recommended:HH:mm}.");
    }
}
