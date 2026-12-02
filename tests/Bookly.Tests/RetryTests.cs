using System.Net.Http.Json;
using Bookly.Domain;
using Bookly.Infrastructure.Bookings;
using Bookly.Web.Api;
using Microsoft.EntityFrameworkCore;

namespace Bookly.Tests;

/// <summary>Things that happen twice in real life: double taps, retries over a bad connection, two app instances.</summary>
public class RetryTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly DateTimeOffset MondayTen = TestApp.CairoTime(12, 7, 10);

    private async Task<BookResult> BookWithKeyAsync(Seeded s, DateTimeOffset start, string key)
    {
        await using var db = await app.Dbs.OpenAsync(s.Business.Id);
        return await app.Bookings.BookAsync(db, s.Business,
            new BookRequest(s.Service.Id, s.Sara.Id, start, new Customer("Guest Person", "retry@example.com", null), key), default);
    }

    [Fact]
    public async Task Same_idempotency_key_returns_the_first_booking()
    {
        var s = await app.SeedAsync();

        var first = Expect.Booked(await BookWithKeyAsync(s, MondayTen, "tap-1"));
        var again = Expect.Booked(await BookWithKeyAsync(s, MondayTen, "tap-1"));

        Assert.Equal(first.Booking.Id, again.Booking.Id);
        await using var db = await app.Dbs.OpenAsync(s.Business.Id);
        Assert.Equal(1, await db.Bookings.CountAsync());
    }

    [Fact]
    public async Task Parallel_retries_with_one_key_make_one_booking()
    {
        var s = await app.SeedAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => BookWithKeyAsync(s, MondayTen, "flaky-wifi"))));

        Assert.All(results, r => Assert.True(r is Booked));
        Assert.Single(results.Select(r => Expect.Booked(r).Booking.Id).Distinct());
    }

    [Fact]
    public async Task Different_keys_are_different_bookings()
    {
        var s = await app.SeedAsync();

        Expect.Booked(await BookWithKeyAsync(s, MondayTen, "first"));
        var second = await BookWithKeyAsync(s, MondayTen.AddHours(1), "second");

        Assert.True(second is Booked);
    }

    [Fact]
    public async Task Api_honours_the_idempotency_key_header()
    {
        var s = await app.SeedAsync();
        var http = app.CreateClient();
        var body = new CreateBookingDto(s.Service.Id, null, MondayTen, "Mona Saeed", "mona@example.com", null, null);

        async Task<BookingDto> PostAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/businesses/{s.Business.Slug}/bookings") { Content = JsonContent.Create(body) };
            request.Headers.Add("Idempotency-Key", "order-42");
            var response = await http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<BookingDto>())!;
        }

        var first = await PostAsync();
        var second = await PostAsync();

        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public void New_staff_get_a_colour_nobody_has_yet()
    {
        Assert.Equal(StaffColors.Palette[0], StaffColors.Next([]));
        Assert.Equal(StaffColors.Palette[2], StaffColors.Next([StaffColors.Palette[0], StaffColors.Palette[1].ToLowerInvariant()]));
        Assert.Equal(StaffColors.Palette[1], StaffColors.Next(StaffColors.Palette.Append("#000000")));
    }
}

public class TwoInstanceTests
{
    [Fact]
    public async Task Two_reminder_runs_at_once_queue_one_reminder()
    {
        using var app = new TestApp();
        var s = await app.SeedAsync();
        await app.BookAsync(s, TestApp.CairoTime(12, 9, 11), s.Sara.Id, "twice@example.com");
        app.Clock.SetUtcNow(TestApp.CairoTime(12, 8, 12));

        await Task.WhenAll(Task.Run(() => app.Reminders.RunOnceAsync(default)), Task.Run(() => app.Reminders.RunOnceAsync(default)));

        Assert.Single(await app.EmailsToAsync("twice@example.com"), e => e.Kind == "reminder");
    }
}
