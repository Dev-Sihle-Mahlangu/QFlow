using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Enums;
using QFlow.Tests.Services;

namespace QFlow.Tests.IntegrationTests;

public class BookingTests
{
    [Fact]
    public async Task Books_an_available_slot_and_issues_a_ticket()
    {
        using var t = new TestDb();
        var s = t.Create();

        var result = await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00"));

        Assert.True(result.Success, result.Error);
        Assert.Equal("A001", result.Data!.TicketNumber);
        Assert.StartsWith("QF-", result.Data.BookingReference);
        Assert.Equal("Confirmed", result.Data.Status);
    }

    [Fact]
    public async Task Ticket_numbers_increase_and_are_unique_per_branch_and_day()
    {
        using var t = new TestDb(counterCount: 3);
        var s = t.Create();

        var one = await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00"));
        var two = await s.Appointments.BookAsync(t.CustomerBId, t.Request("11:00"));

        Assert.Equal("A001", one.Data!.TicketNumber);
        Assert.Equal("A002", two.Data!.TicketNumber);
    }

    [Fact]
    public async Task Cannot_book_in_the_past()
    {
        using var t = new TestDb();
        var s = t.Create();
        t.Clock.Advance(TimeSpan.FromHours(3)); // 11:00 local

        var result = await s.Appointments.BookAsync(t.CustomerAId, t.Request("09:00"));

        Assert.False(result.Success);
    }

    [Fact]
    public async Task Cannot_book_outside_operating_hours()
    {
        using var t = new TestDb();
        var s = t.Create();

        Assert.False((await s.Appointments.BookAsync(t.CustomerAId, t.Request("07:00"))).Success);
        Assert.False((await s.Appointments.BookAsync(t.CustomerAId, t.Request("15:45"))).Success); // would end after closing
        Assert.False((await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00", "2026-12-27"))).Success); // Sunday
    }

    [Fact]
    public async Task Cannot_book_beyond_the_advance_booking_limit()
    {
        using var t = new TestDb();
        var s = t.Create();
        var far = t.Clock.Today.AddDays(90).ToString("yyyy-MM-dd");

        Assert.False((await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00", far))).Success);
    }

    [Fact]
    public async Task Prevents_overbooking_when_all_counters_are_taken()
    {
        using var t = new TestDb(counterCount: 1);
        var s = t.Create();

        var first = await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00"));
        var second = await s.Appointments.BookAsync(t.CustomerBId, t.Request("10:00"));
        var overlapping = await s.Appointments.BookAsync(t.CustomerCId, t.Request("10:15"));

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.False(overlapping.Success);
    }

    [Fact]
    public async Task Slot_list_hides_taken_slots_and_shows_remaining_capacity()
    {
        using var t = new TestDb(counterCount: 2);
        var s = t.Create();
        await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00"));

        var slots = await s.Appointments.GetAvailableSlotsAsync(t.BranchId, t.ServiceId, t.Clock.Today);

        Assert.Equal(1, slots.First(x => x.Time == "10:00").Remaining);
        Assert.Equal(2, slots.First(x => x.Time == "12:00").Remaining);
    }

    [Fact]
    public async Task Daily_capacity_limit_is_enforced()
    {
        using var t = new TestDb(counterCount: 3, dailyCapacity: 2);
        var s = t.Create();

        Assert.True((await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00"))).Success);
        Assert.True((await s.Appointments.BookAsync(t.CustomerBId, t.Request("11:00"))).Success);
        Assert.False((await s.Appointments.BookAsync(t.CustomerCId, t.Request("12:00"))).Success);
    }

    [Fact]
    public async Task A_customer_cannot_hold_two_overlapping_appointments()
    {
        using var t = new TestDb(counterCount: 3);
        var s = t.Create();

        Assert.True((await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00"))).Success);
        Assert.False((await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:15"))).Success);
    }

    [Fact]
    public async Task Two_simultaneous_requests_for_the_last_slot_only_one_succeeds()
    {
        using var t = new TestDb(counterCount: 1);

        var tasks = new[] { t.CustomerAId, t.CustomerBId, t.CustomerCId }
            .Select(id => Task.Run(() => t.Create().Appointments.BookAsync(id, t.Request("10:00"))))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.Success));
        using var db = t.NewContext();
        Assert.Equal(1, await db.Appointments.CountAsync(a => a.Status == AppointmentStatus.Confirmed));
        Assert.Equal(1, await db.QueueTickets.CountAsync());
    }

    [Fact]
    public async Task Concurrent_bookings_for_different_slots_get_unique_ticket_numbers()
    {
        using var t = new TestDb(counterCount: 5);
        var times = new[] { "09:00", "09:30", "10:00", "10:30", "11:00" };
        var customers = new[] { t.CustomerAId, t.CustomerBId, t.CustomerCId };

        var results = await Task.WhenAll(times.Select((time, i) =>
            Task.Run(() => t.Create().Appointments.BookAsync(customers[i % 3], t.Request(time)))));

        Assert.All(results, r => Assert.True(r.Success, r.Error));
        var numbers = results.Select(r => r.Data!.TicketNumber).ToList();
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
    }

    [Fact]
    public async Task Booking_creates_a_notification_without_duplicates()
    {
        using var t = new TestDb();
        var s = t.Create();
        var booked = await s.Appointments.BookAsync(t.CustomerAId, t.Request("10:00"));

        await s.Notifications.NotifyAsync(t.CustomerAId, NotificationType.Booked, "again", $"booked:{booked.Data!.AppointmentId}");

        Assert.Equal(1, await s.Db.Notifications.CountAsync(n => n.UserId == t.CustomerAId));
    }
}

public class CancelAndRescheduleTests
{
    [Fact]
    public async Task Customer_can_cancel_an_upcoming_appointment_and_the_slot_is_freed()
    {
        using var t = new TestDb(counterCount: 1);
        var s = t.Create();
        var booked = await s.Appointments.BookAsync(t.CustomerAId, t.Request("12:00"));

        var cancel = await s.Appointments.CancelAsync(t.CustomerAId, booked.Data!.AppointmentId);
        var rebook = await s.Appointments.BookAsync(t.CustomerBId, t.Request("12:00"));

        Assert.True(cancel.Success, cancel.Error);
        Assert.True(rebook.Success, rebook.Error);
        Assert.Equal(QueueStatus.Cancelled, (await s.Db.QueueTickets.AsNoTracking().FirstAsync(x => x.AppointmentId == booked.Data.AppointmentId)).QueueStatus);
    }

    [Fact]
    public async Task Cancellation_is_blocked_inside_the_cut_off_window()
    {
        using var t = new TestDb();
        var s = t.Create();
        var booked = await s.Appointments.BookAsync(t.CustomerAId, t.Request("09:00")); // 60 min away, cut-off is 60 -> allowed
        t.Clock.Advance(TimeSpan.FromMinutes(10));

        var cancel = await s.Appointments.CancelAsync(t.CustomerAId, booked.Data!.AppointmentId);

        Assert.False(cancel.Success);
    }

    [Fact]
    public async Task Customers_cannot_cancel_someone_elses_appointment()
    {
        using var t = new TestDb();
        var s = t.Create();
        var booked = await s.Appointments.BookAsync(t.CustomerAId, t.Request("12:00"));

        var result = await s.Appointments.CancelAsync(t.CustomerBId, booked.Data!.AppointmentId);

        Assert.False(result.Success);
        Assert.Null(await s.Appointments.GetForCustomerAsync(t.CustomerBId, booked.Data.AppointmentId));
    }

    [Fact]
    public async Task Reschedule_moves_the_appointment_and_keeps_the_reference()
    {
        using var t = new TestDb();
        var s = t.Create();
        var booked = await s.Appointments.BookAsync(t.CustomerAId, t.Request("12:00"));

        var moved = await s.Appointments.RescheduleAsync(t.CustomerAId, booked.Data!.AppointmentId,
            new RescheduleRequest { Date = t.Clock.Today.ToString("yyyy-MM-dd"), Time = "13:00" });

        Assert.True(moved.Success, moved.Error);
        Assert.Equal("13:00", moved.Data!.Time);
        Assert.Equal(booked.Data.BookingReference, moved.Data.BookingReference);
    }

    [Fact]
    public async Task Reschedule_to_a_full_slot_fails_and_leaves_the_original_untouched()
    {
        using var t = new TestDb(counterCount: 1);
        var s = t.Create();
        var mine = await s.Appointments.BookAsync(t.CustomerAId, t.Request("12:00"));
        await s.Appointments.BookAsync(t.CustomerBId, t.Request("13:00"));

        var moved = await s.Appointments.RescheduleAsync(t.CustomerAId, mine.Data!.AppointmentId,
            new RescheduleRequest { Date = t.Clock.Today.ToString("yyyy-MM-dd"), Time = "13:00" });

        Assert.False(moved.Success);
        Assert.Equal("12:00", (await s.Appointments.GetForCustomerAsync(t.CustomerAId, mine.Data.AppointmentId))!.Time);
    }

    [Fact]
    public async Task Reschedule_to_another_day_issues_a_new_ticket_for_that_day()
    {
        using var t = new TestDb();
        var s = t.Create();
        var booked = await s.Appointments.BookAsync(t.CustomerAId, t.Request("12:00"));
        var tomorrow = t.Clock.Today.AddDays(1).ToString("yyyy-MM-dd");

        var moved = await s.Appointments.RescheduleAsync(t.CustomerAId, booked.Data!.AppointmentId,
            new RescheduleRequest { Date = tomorrow, Time = "09:00" });

        Assert.True(moved.Success, moved.Error);
        Assert.Equal("A001", moved.Data!.TicketNumber);
        Assert.Equal(tomorrow, moved.Data.Date);
    }
}
