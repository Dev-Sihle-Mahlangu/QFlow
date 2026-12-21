using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Enums;
using QFlow.Tests.Services;

namespace QFlow.Tests.IntegrationTests;

public class QueueTests
{
    private static async Task<int> BookAsync(TestDb t, TestDb.Services s, string customer, string time)
    {
        var r = await s.Appointments.BookAsync(customer, t.Request(time));
        Assert.True(r.Success, r.Error);
        return r.Data!.AppointmentId;
    }

    private static async Task<int> TicketIdAsync(TestDb.Services s, int appointmentId) =>
        (await s.Db.QueueTickets.AsNoTracking().FirstAsync(x => x.AppointmentId == appointmentId)).QueueTicketId;

    [Fact]
    public async Task Check_in_moves_a_confirmed_ticket_to_waiting()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));

        var result = await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id);

        Assert.True(result.Success, result.Error);
        var ticket = await s.Db.QueueTickets.AsNoTracking().FirstAsync(x => x.AppointmentId == id);
        Assert.Equal(QueueStatus.Waiting, ticket.QueueStatus);
        Assert.NotNull(ticket.CheckInTime);
    }

    [Fact]
    public async Task Duplicate_check_in_is_rejected()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));

        Assert.True((await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id)).Success);
        Assert.False((await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id)).Success);
    }

    [Fact]
    public async Task Check_in_is_blocked_before_the_window_opens_but_staff_can_override()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "15:00"); // 7h away, window opens 60 min before

        Assert.False((await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id)).Success);
        Assert.True((await s.CheckIn.CheckInByStaffAsync(t.Agent, id)).Success);
    }

    [Fact]
    public async Task Customers_cannot_check_in_someone_elses_appointment()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));

        Assert.False((await s.CheckIn.CheckInCustomerAsync(t.CustomerBId, id)).Success);
    }

    [Fact]
    public async Task Kiosk_check_in_works_with_reference_and_rejects_unknown_codes()
    {
        using var t = new TestDb();
        var s = t.Create();
        var booked = await s.Appointments.BookAsync(t.CustomerAId, t.Request("08:30"));
        t.Clock.Advance(TimeSpan.FromMinutes(20));

        Assert.False((await s.CheckIn.CheckInAtKioskAsync(t.BranchId, "NOPE")).Success);
        Assert.True((await s.CheckIn.CheckInAtKioskAsync(t.BranchId, booked.Data!.BookingReference.ToLower())).Success);
    }

    [Fact]
    public async Task Staff_from_another_branch_cannot_check_in()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        var outsider = new ActingUser("x", t.BranchId + 99, false, false);

        Assert.False((await s.CheckIn.CheckInByStaffAsync(outsider, id)).Success);
    }

    [Fact]
    public async Task Call_next_picks_the_correct_customer_and_marks_counter_busy()
    {
        using var t = new TestDb(counterCount: 2);
        var s = t.Create();
        var first = await BookAsync(t, s, t.CustomerAId, "08:30");
        var second = await BookAsync(t, s, t.CustomerBId, "09:00");
        t.Clock.Advance(TimeSpan.FromMinutes(30));
        await s.CheckIn.CheckInByStaffAsync(t.Agent, second); // arrives first but has a later slot
        await s.CheckIn.CheckInByStaffAsync(t.Agent, first);

        var called = await s.Queue.CallNextAsync(t.Agent);

        Assert.True(called.Success, called.Error);
        Assert.Equal("A001", called.Data!.TicketNumber); // earlier scheduled time goes first
        Assert.Equal(CounterStatus.Busy, (await s.Db.ServiceCounters.AsNoTracking().FirstAsync(c => c.CounterId == t.CounterId)).Status);
    }

    [Fact]
    public async Task Customers_who_have_not_checked_in_are_never_called()
    {
        using var t = new TestDb();
        var s = t.Create();
        await BookAsync(t, s, t.CustomerAId, "08:30");

        var result = await s.Queue.CallNextAsync(t.Agent);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task Full_service_flow_call_start_complete_records_timestamps_and_notifies()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id);
        var ticketId = await TicketIdAsync(s, id);

        Assert.True((await s.Queue.CallNextAsync(t.Agent)).Success);
        t.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await s.Queue.StartAsync(t.Agent, ticketId)).Success);
        t.Clock.Advance(TimeSpan.FromMinutes(12));
        Assert.True((await s.Queue.CompleteAsync(t.Agent, ticketId, "Documents verified")).Success);

        var ticket = await s.Db.QueueTickets.AsNoTracking().FirstAsync(x => x.QueueTicketId == ticketId);
        Assert.Equal(QueueStatus.Completed, ticket.QueueStatus);
        Assert.NotNull(ticket.CalledTime);
        Assert.NotNull(ticket.ServiceStartTime);
        Assert.NotNull(ticket.ServiceEndTime);
        Assert.Equal("Documents verified", ticket.ServiceNotes);
        Assert.Equal(CounterStatus.Available, (await s.Db.ServiceCounters.AsNoTracking().FirstAsync(c => c.CounterId == t.CounterId)).Status);
        Assert.Equal(AppointmentStatus.Completed, (await s.Db.Appointments.AsNoTracking().FirstAsync(a => a.AppointmentId == id)).Status);

        var types = await s.Db.Notifications.AsNoTracking().Where(n => n.UserId == t.CustomerAId).Select(n => n.NotificationType).ToListAsync();
        Assert.Contains(NotificationType.Called, types);
        Assert.Contains(NotificationType.Completed, types);
    }

    [Fact]
    public async Task A_service_cannot_be_started_or_completed_out_of_order()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id);
        var ticketId = await TicketIdAsync(s, id);

        Assert.False((await s.Queue.StartAsync(t.Agent, ticketId)).Success);    // not called yet
        await s.Queue.CallNextAsync(t.Agent);
        Assert.False((await s.Queue.CompleteAsync(t.Agent, ticketId, null)).Success); // not started yet
    }

    [Fact]
    public async Task A_ticket_cannot_be_called_twice()
    {
        using var t = new TestDb(counterCount: 2);
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id);
        var ticketId = await TicketIdAsync(s, id);

        Assert.True((await s.Queue.CallTicketAsync(t.Agent, ticketId)).Success);
        Assert.False((await s.Queue.CallTicketAsync(t.Agent, ticketId)).Success);
    }

    [Fact]
    public async Task Two_agents_racing_for_one_waiting_customer_only_one_wins()
    {
        using var t = new TestDb(counterCount: 2);
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id);

        // Second agent on counter 2.
        string agent2;
        await using (var db = t.NewContext())
        {
            agent2 = Guid.NewGuid().ToString();
            db.Users.Add(new QFlow.Core.Entities.ApplicationUser { Id = agent2, UserName = "agent2", NormalizedUserName = "AGENT2", Email = "agent2@test", FirstName = "Two", LastName = "Agent", BranchId = t.BranchId });
            await db.SaveChangesAsync();
            var c2 = await db.ServiceCounters.FirstAsync(c => c.BranchId == t.BranchId && c.CounterNumber == 2);
            c2.AssignedAgentId = agent2;
            await db.SaveChangesAsync();
        }

        var actor2 = new ActingUser(agent2, t.BranchId, false, false);
        var results = await Task.WhenAll(
            Task.Run(() => t.Create().Queue.CallNextAsync(t.Agent)),
            Task.Run(() => t.Create().Queue.CallNextAsync(actor2)));

        Assert.Equal(1, results.Count(r => r.Success));
        await using var check = t.NewContext();
        Assert.Equal(1, await check.QueueTickets.CountAsync(x => x.QueueStatus == QueueStatus.Called));
    }

    [Fact]
    public async Task Agents_cannot_operate_on_another_branchs_tickets()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id);
        var ticketId = await TicketIdAsync(s, id);
        var outsider = new ActingUser("outsider", t.BranchId + 5, false, false);

        Assert.False((await s.Queue.CallTicketAsync(outsider, ticketId)).Success);
        Assert.False((await s.Queue.NoShowAsync(outsider, ticketId)).Success);
    }

    [Fact]
    public async Task No_show_is_blocked_during_the_grace_period_then_allowed()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        var ticketId = await TicketIdAsync(s, id);
        var manager = new ActingUser(t.AgentId, t.BranchId, false, true);

        t.Clock.Advance(TimeSpan.FromMinutes(40)); // 08:40, grace 15 -> 08:45
        Assert.False((await s.Queue.NoShowAsync(manager, ticketId)).Success);

        t.Clock.Advance(TimeSpan.FromMinutes(10)); // 08:50
        Assert.True((await s.Queue.NoShowAsync(manager, ticketId)).Success);
        Assert.Equal(AppointmentStatus.NoShow, (await s.Db.Appointments.AsNoTracking().FirstAsync(a => a.AppointmentId == id)).Status);
    }

    [Fact]
    public async Task Marking_a_called_customer_absent_frees_the_counter()
    {
        using var t = new TestDb();
        var s = t.Create();
        var id = await BookAsync(t, s, t.CustomerAId, "08:30");
        t.Clock.Advance(TimeSpan.FromMinutes(20));
        await s.CheckIn.CheckInCustomerAsync(t.CustomerAId, id);
        var ticketId = await TicketIdAsync(s, id);
        await s.Queue.CallNextAsync(t.Agent);

        Assert.True((await s.Queue.NoShowAsync(t.Agent, ticketId)).Success);
        Assert.Equal(CounterStatus.Available, (await s.Db.ServiceCounters.AsNoTracking().FirstAsync(c => c.CounterId == t.CounterId)).Status);
    }
}
