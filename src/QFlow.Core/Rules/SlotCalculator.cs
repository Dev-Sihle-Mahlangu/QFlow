namespace QFlow.Core.Rules;

public static class SlotCalculator
{
    /// <summary>All start times from opening so that the service still ends by closing time.</summary>
    public static IEnumerable<TimeOnly> GenerateStartTimes(TimeOnly opening, TimeOnly closing, int durationMinutes, int intervalMinutes)
    {
        if (durationMinutes <= 0 || intervalMinutes <= 0)
        {
            yield break;
        }

        var start = opening.Hour * 60 + opening.Minute;
        var end = closing.Hour * 60 + closing.Minute;

        for (var minute = start; minute + durationMinutes <= end; minute += intervalMinutes)
        {
            yield return new TimeOnly(minute / 60, minute % 60);
        }
    }

    public static bool Overlaps(TimeOnly startA, int durationA, TimeOnly startB, int durationB)
    {
        var a1 = startA.Hour * 60 + startA.Minute;
        var a2 = a1 + durationA;
        var b1 = startB.Hour * 60 + startB.Minute;
        var b2 = b1 + durationB;
        return a1 < b2 && b1 < a2;
    }
}

public enum CheckInWindowState { Early, Open, Late }

public static class CheckInWindow
{
    public static CheckInWindowState Evaluate(DateTime appointmentLocal, DateTime nowLocal, int opensMinutesBefore, int closesMinutesAfter)
    {
        if (nowLocal < appointmentLocal.AddMinutes(-opensMinutesBefore)) return CheckInWindowState.Early;
        if (nowLocal > appointmentLocal.AddMinutes(closesMinutesAfter)) return CheckInWindowState.Late;
        return CheckInWindowState.Open;
    }
}

public static class Access
{
    /// <summary>Admins can access every branch; other staff only their own.</summary>
    public static bool CanAccessBranch(bool isAdmin, int? actorBranchId, int branchId) =>
        isAdmin || (actorBranchId.HasValue && actorBranchId.Value == branchId);
}
