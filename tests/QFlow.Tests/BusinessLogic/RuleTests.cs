using QFlow.Core.Enums;
using QFlow.Core.Rules;

namespace QFlow.Tests.BusinessLogic;

public class QueueStatusRuleTests
{
    [Theory]
    [InlineData(QueueStatus.Confirmed, QueueStatus.CheckedIn)]
    [InlineData(QueueStatus.CheckedIn, QueueStatus.Waiting)]
    [InlineData(QueueStatus.Waiting, QueueStatus.Called)]
    [InlineData(QueueStatus.Called, QueueStatus.InService)]
    [InlineData(QueueStatus.Called, QueueStatus.Waiting)]
    [InlineData(QueueStatus.InService, QueueStatus.Completed)]
    public void Valid_transitions_are_allowed(QueueStatus from, QueueStatus to) =>
        Assert.True(QueueStatusRules.CanTransition(from, to));

    [Theory]
    [InlineData(QueueStatus.Waiting, QueueStatus.InService)]
    [InlineData(QueueStatus.Confirmed, QueueStatus.Called)]
    [InlineData(QueueStatus.InService, QueueStatus.Cancelled)]
    [InlineData(QueueStatus.Called, QueueStatus.Completed)]
    public void Invalid_transitions_are_rejected(QueueStatus from, QueueStatus to) =>
        Assert.False(QueueStatusRules.CanTransition(from, to));

    [Theory]
    [InlineData(QueueStatus.Completed)]
    [InlineData(QueueStatus.Cancelled)]
    [InlineData(QueueStatus.NoShow)]
    public void Terminal_states_allow_no_transitions(QueueStatus terminal)
    {
        foreach (var target in Enum.GetValues<QueueStatus>())
        {
            Assert.False(QueueStatusRules.CanTransition(terminal, target));
        }
    }
}

public class WaitingTimeCalculatorTests
{
    [Fact]
    public void Matches_the_documented_example_of_24_minutes()
    {
        var result = WaitingTimeCalculator.Calculate(Enumerable.Repeat(6.0, 12), Array.Empty<double>(), 3);
        Assert.Equal(24, result.WaitMinutes);
    }

    [Fact]
    public void Reports_no_counters_when_none_are_available()
    {
        var result = WaitingTimeCalculator.Calculate(new[] { 5.0 }, Array.Empty<double>(), 0);
        Assert.True(result.NoCountersAvailable);
        Assert.Null(result.WaitMinutes);
    }

    [Fact]
    public void Includes_remaining_time_of_active_sessions() =>
        Assert.Equal(10, WaitingTimeCalculator.Calculate(new[] { 6.0 }, new[] { 4.0 }, 1).WaitMinutes);

    [Fact]
    public void Overrunning_sessions_count_as_zero_remaining() =>
        Assert.Equal(0, WaitingTimeCalculator.RemainingMinutes(10, DateTime.UtcNow.AddMinutes(-15), DateTime.UtcNow));

    [Fact]
    public void Uses_configured_duration_with_too_little_history() =>
        Assert.Equal(6, WaitingTimeCalculator.ChooseDuration(6, new List<double> { 20, 20 }));

    [Fact]
    public void Uses_historical_average_with_enough_history() =>
        Assert.Equal(8, WaitingTimeCalculator.ChooseDuration(6, Enumerable.Repeat(8.0, 10).ToList()), 5);
}

public class QueueOrderingTests
{
    private static readonly DateTime T0 = new(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Early_arrivals_wait_for_their_slot_and_late_arrivals_do_not_jump_ahead()
    {
        var earlyArrival = new QueueCandidate(1, 1, T0.AddMinutes(30), T0.AddMinutes(20));
        var lateArrival = new QueueCandidate(2, 1, T0.AddMinutes(10), T0.AddMinutes(40));
        var onTime = new QueueCandidate(3, 1, T0.AddMinutes(20), T0.AddMinutes(15));

        var order = QueueOrdering.Sort(new[] { lateArrival, earlyArrival, onTime }).Select(c => c.TicketId);

        Assert.Equal(new[] { 3, 1, 2 }, order);
    }

    [Fact]
    public void Ties_break_by_check_in_time_then_ticket_id()
    {
        var a = new QueueCandidate(5, 1, T0, T0.AddMinutes(-5));
        var b = new QueueCandidate(4, 1, T0, T0.AddMinutes(-10));
        var c = new QueueCandidate(3, 1, T0, T0.AddMinutes(-10));

        Assert.Equal(new[] { 3, 4, 5 }, QueueOrdering.Sort(new[] { a, b, c }).Select(x => x.TicketId));
    }
}

public class ArrivalRecommendationTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 10, 0, 0);

    [Fact]
    public void Recommends_arrival_buffer_minutes_before_service()
    {
        var advice = ArrivalRecommendation.Create(new DateTime(2026, 12, 21, 11, 0, 0), Now, 15, false, false);
        Assert.Equal(new DateTime(2026, 12, 21, 10, 45, 0), advice.RecommendedArrivalLocal);
        Assert.Contains("10:45", advice.Message);
    }

    [Fact]
    public void Tells_customer_to_head_to_branch_when_time_has_passed() =>
        Assert.StartsWith("Please head", ArrivalRecommendation.Create(new DateTime(2026, 12, 21, 10, 10, 0), Now, 15, false, false).Message);

    [Fact]
    public void Gives_no_time_once_checked_in() =>
        Assert.Null(ArrivalRecommendation.Create(new DateTime(2026, 12, 21, 11, 0, 0), Now, 15, true, false).RecommendedArrivalLocal);
}

public class SlotAndWindowTests
{
    [Fact]
    public void Generates_slots_that_finish_before_closing()
    {
        var starts = SlotCalculator.GenerateStartTimes(new TimeOnly(8, 0), new TimeOnly(10, 0), 30, 15).ToList();
        Assert.Equal(new TimeOnly(8, 0), starts.First());
        Assert.Equal(new TimeOnly(9, 30), starts.Last());
    }

    [Fact]
    public void Adjacent_appointments_do_not_overlap()
    {
        Assert.True(SlotCalculator.Overlaps(new TimeOnly(9, 0), 30, new TimeOnly(9, 15), 30));
        Assert.False(SlotCalculator.Overlaps(new TimeOnly(9, 0), 30, new TimeOnly(9, 30), 30));
    }

    [Theory]
    [InlineData(-90, CheckInWindowState.Early)]
    [InlineData(-30, CheckInWindowState.Open)]
    [InlineData(45, CheckInWindowState.Late)]
    public void Check_in_window_states(int minutesFromAppointment, CheckInWindowState expected)
    {
        var appointment = new DateTime(2026, 12, 21, 10, 0, 0);
        Assert.Equal(expected, CheckInWindow.Evaluate(appointment, appointment.AddMinutes(minutesFromAppointment), 60, 30));
    }

    [Fact]
    public void Branch_access_rules()
    {
        Assert.True(Access.CanAccessBranch(true, null, 5));
        Assert.True(Access.CanAccessBranch(false, 2, 2));
        Assert.False(Access.CanAccessBranch(false, 2, 3));
        Assert.False(Access.CanAccessBranch(false, null, 3));
    }
}
