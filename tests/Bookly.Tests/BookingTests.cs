using Bookly.Domain;
using Bookly.Infrastructure.Bookings;
using Microsoft.EntityFrameworkCore;

namespace Bookly.Tests;

public class BookingTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly DateTimeOffset MondayTen = TestApp.CairoTime(12, 7, 10);

    [Fact]
    public async Task Parallel_bookings_for_the_same_slot_only_one_wins()
    {
        var s = await app.SeedAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(i => Task.Run(() => app.BookAsync(s, MondayTen, s.Sara.Id, $"racer{i}@example.com"))));

        Assert.Single(results, r => r is Booked);
        Assert.Equal(7, results.Count(r => r is SlotTaken));

        await using var db = await app.Dbs.OpenAsync(s.Business.Id);
        Assert.Equal(1, await db.Bookings.CountAsync(b => b.StaffMemberId == s.Sara.Id && b.StartUtc == MondayTen));
    }

    [Fact]
    public async Task Anyone_falls_back_to_the_next_free_staff_member()
    {
        var s = await app.SeedAsync();

        var first = await app.BookAsync(s, MondayTen, staffId: null);
        var second = await app.BookAsync(s, MondayTen, staffId: null);
        var third = await app.BookAsync(s, MondayTen, staffId: null);

        Assert.True(first is Booked);
        Assert.True(second is Booked);
        Assert.True(third is SlotTaken);
        Assert.NotEqual(Expect.Booked(first).Booking.StaffMemberId, Expect.Booked(second).Booking.StaffMemberId);
    }

    [Fact]
    public async Task Slot_is_hidden_once_booked_and_back_after_cancelling()
    {
        var s = await app.SeedAsync();
        var day = new DateOnly(2026, 12, 7);

        var booked = Expect.Booked(await app.BookAsync(s, MondayTen, s.Sara.Id));

        await using var db = await app.Dbs.OpenAsync(s.Business.Id);
        var after = await app.Bookings.FreeSlotsAsync(db, s.Business, s.Service.Id, s.Sara.Id, day, default);
        Assert.DoesNotContain(after, x => x.StartUtc == MondayTen);

        Assert.True(await app.Bookings.CancelAsync(db, s.Business, booked.Booking.Id, default));
        var again = await app.Bookings.FreeSlotsAsync(db, s.Business, s.Service.Id, s.Sara.Id, day, default);
        Assert.Contains(again, x => x.StartUtc == MondayTen);
    }

    [Fact]
    public async Task Month_view_counts_match_the_times_offered_each_day()
    {
        var s = await app.SeedAsync();
        await app.BookAsync(s, MondayTen, staffId: null, "month@example.com");
        var first = new DateOnly(2026, 12, 6);
        var last = new DateOnly(2026, 12, 12);

        await using var db = await app.Dbs.OpenAsync(s.Business.Id);
        var counts = await app.Bookings.FreeDaysAsync(db, s.Business, s.Service.Id, null, first, last, default);

        for (var d = first; d <= last; d = d.AddDays(1))
            Assert.Equal((await app.Bookings.FreeSlotsAsync(db, s.Business, s.Service.Id, null, d, default)).Count, counts[d]);
    }

    [Fact]
    public async Task Moving_a_booking_can_overlap_its_own_old_time_and_keeps_the_same_person()
    {
        var s = await app.SeedAsync();
        var booked = Expect.Booked(await app.BookAsync(s, MondayTen, s.Omar.Id, "mover@example.com"));

        await using var db = await app.Dbs.OpenAsync(s.Business.Id);
        var moved = await app.Bookings.RescheduleAsync(db, s.Business, booked.Booking.Id, MondayTen.AddMinutes(15), staffId: null, default);

        var result = Expect.Booked(moved);
        Assert.Equal(s.Omar.Id, result.Booking.StaffMemberId);
        Assert.Equal(MondayTen.AddMinutes(15), result.Booking.StartUtc);
        Assert.Contains(await app.EmailsToAsync("mover@example.com"), e => e.Kind == "rescheduled");
    }

    [Fact]
    public async Task A_business_never_sees_another_business_data()
    {
        var a = await app.SeedAsync();
        var b = await app.SeedAsync();
        var theirs = Expect.Booked(await app.BookAsync(b, MondayTen, b.Sara.Id));

        await using var db = await app.Dbs.OpenAsync(a.Business.Id);

        Assert.False(await db.Bookings.AnyAsync(x => x.Id == theirs.Booking.Id));
        Assert.Equal([a.Service.Id], await db.Services.Select(x => x.Id).ToListAsync());
        Assert.False(await app.Bookings.CancelAsync(db, a.Business, theirs.Booking.Id, default));
        Assert.True(await db.Bookings.IgnoreQueryFilters().AnyAsync(x => x.Id == theirs.Booking.Id));
    }

    [Fact]
    public async Task Confirmation_email_is_queued_with_a_calendar_invite()
    {
        var s = await app.SeedAsync();
        await app.BookAsync(s, MondayTen, s.Sara.Id, "invite@example.com");

        var email = Assert.Single(await app.EmailsToAsync("invite@example.com"));
        Assert.Equal("confirmed", email.Kind);
        Assert.Contains("DTSTART:20261207T080000Z", email.Calendar, StringComparison.Ordinal);
        Assert.Contains("DTEND:20261207T083000Z", email.Calendar, StringComparison.Ordinal);
        Assert.Contains("/m/", email.Html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "a@example.com")]
    [InlineData("Ali", "not-an-email")]
    [InlineData("Ali", "ali@localhost")]
    public async Task Invalid_customer_details_are_rejected(string name, string email)
    {
        var s = await app.SeedAsync();
        await using var db = await app.Dbs.OpenAsync(s.Business.Id);

        var result = await app.Bookings.BookAsync(db, s.Business,
            new BookRequest(s.Service.Id, s.Sara.Id, MondayTen, new Customer(name, email, null)), default);

        Assert.True(result is Rejected);
    }

    [Fact]
    public async Task Time_outside_opening_hours_is_not_bookable()
    {
        var s = await app.SeedAsync();

        Assert.True(await app.BookAsync(s, TestApp.CairoTime(12, 7, 8, 30), s.Sara.Id) is SlotTaken);
        Assert.True(await app.BookAsync(s, TestApp.CairoTime(12, 7, 10, 7), s.Sara.Id) is SlotTaken); // off the 15-minute grid
    }
}

public class ReminderTests
{
    [Fact]
    public async Task Reminder_is_queued_once_about_a_day_before()
    {
        using var app = new TestApp();
        var s = await app.SeedAsync();
        await app.BookAsync(s, TestApp.CairoTime(12, 9, 11), s.Sara.Id, "remind@example.com");

        app.Clock.SetUtcNow(TestApp.CairoTime(12, 8, 10)); // 25h before: too early
        await app.Reminders.RunOnceAsync(default);
        Assert.DoesNotContain(await app.EmailsToAsync("remind@example.com"), e => e.Kind == "reminder");

        app.Clock.SetUtcNow(TestApp.CairoTime(12, 8, 12)); // 23h before
        await app.Reminders.RunOnceAsync(default);
        await app.Reminders.RunOnceAsync(default);

        Assert.Single(await app.EmailsToAsync("remind@example.com"), e => e.Kind == "reminder");
    }

    [Fact]
    public async Task No_reminder_for_a_booking_made_the_same_day()
    {
        using var app = new TestApp();
        var s = await app.SeedAsync();
        await app.BookAsync(s, TestApp.CairoTime(12, 6, 15), s.Sara.Id, "sameday@example.com");

        await app.Reminders.RunOnceAsync(default);

        Assert.DoesNotContain(await app.EmailsToAsync("sameday@example.com"), e => e.Kind == "reminder");
    }
}
