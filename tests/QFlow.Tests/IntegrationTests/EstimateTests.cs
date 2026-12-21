using QFlow.Tests.Services;

namespace QFlow.Tests.IntegrationTests;

public class EstimateTests
{
    [Fact]
    public async Task Tracker_counts_only_checked_in_customers_ahead_and_updates_after_cancel()
    {
        using var t = new TestDb(counterCount: 1);
        var s = t.Create();
        var a = (await s.Appointments.BookAsync(t.CustomerAId, t.Request("08:30"))).Data!;
        var b = (await s.Appointments.BookAsync(t.CustomerBId, t.Request("09:00"))).Data!;
        t.Clock.Advance(TimeSpan.FromMinutes(30));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, a.AppointmentId);
        await s.CheckIn.CheckInCustomerAsync(t.CustomerBId, b.AppointmentId);

        var tracker = await s.Waiting.GetTrackerAsync(b.TicketId!.Value);
        Assert.Equal(1, tracker!.CustomersAhead);
        Assert.Equal(30, tracker.EstimatedWaitMinutes); // one customer ahead x 30 min / 1 counter

        await s.Appointments.CancelByStaffAsync(t.Agent, a.AppointmentId);
        tracker = await s.Waiting.GetTrackerAsync(b.TicketId!.Value);
        Assert.Equal(0, tracker!.CustomersAhead);
        Assert.Equal(0, tracker.EstimatedWaitMinutes);
    }

    [Fact]
    public async Task Tracker_reports_when_no_counters_are_available()
    {
        using var t = new TestDb(counterCount: 1);
        var s = t.Create();
        var a = (await s.Appointments.BookAsync(t.CustomerAId, t.Request("08:30"))).Data!;
        t.Clock.Advance(TimeSpan.FromMinutes(20));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, a.AppointmentId);

        var counter = s.Db.ServiceCounters.First();
        counter.Status = QFlow.Core.Enums.CounterStatus.Closed;
        await s.Db.SaveChangesAsync();

        var tracker = await s.Waiting.GetTrackerAsync(a.TicketId!.Value);
        Assert.True(tracker!.NoCountersAvailable);
        Assert.Null(tracker.EstimatedWaitMinutes);
    }
}
