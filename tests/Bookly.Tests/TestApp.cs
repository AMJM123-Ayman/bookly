using Bookly.Domain;
using Bookly.Infrastructure.Bookings;
using Bookly.Infrastructure.Data;
using Bookly.Infrastructure.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Bookly.Tests;

public sealed record Seeded(Business Business, Service Service, StaffMember Sara, StaffMember Omar);

public static class Expect
{
    public static Booked Booked(BookResult result) => result switch
    {
        Booked b => b,
        SlotTaken => throw new Xunit.Sdk.XunitException("Expected a booking, but the slot was taken."),
        Rejected r => throw new Xunit.Sdk.XunitException($"Expected a booking, but it was rejected: {r.Reason}"),
    };
}

/// <summary>The real app on a throwaway SQLite file, with a clock the tests control.</summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"bookly-test-{Guid.NewGuid():N}.db");

    // Sunday 6 Dec 2026, 08:00 in Cairo.
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero));

    public TenantDb Dbs => Services.GetRequiredService<TenantDb>();
    public BookingService Bookings => Services.GetRequiredService<BookingService>();
    public ReminderJob Reminders => Services.GetRequiredService<ReminderJob>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_dbPath}");
        builder.UseSetting("Demo:Enabled", "false");
        builder.UseSetting("Email:Mode", "Disabled");
        builder.UseSetting("Links:Secret", "test-only-secret-test-only-secret-0000");
        builder.UseSetting("RateLimiting:BookingsPerMinute", "1000");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            // Tests run the email and reminder jobs by hand.
            services.RemoveAll<IHostedService>();
        });
    }

    public static DateTimeOffset CairoTime(int month, int day, int hour, int minute = 0) =>
        SlotFinder.ToUtc(new DateTime(2026, month, day, hour, minute, 0), Cairo)!.Value;

    /// <summary>A business with one 30-minute service and two staff members working 09:00–17:00 every day.</summary>
    public async Task<Seeded> SeedAsync(string? slug = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BooklyDb>();

        var business = new Business("Test Clinic", slug ?? $"clinic-{Guid.NewGuid():N}"[..20], "Africa/Cairo", "EGP", Clock.GetUtcNow())
        {
            MinNoticeMinutes = 60,
        };
        var service = new Service(business.Id, "Check-up", 30, 500);
        var sara = new StaffMember(business.Id, "Sara Nabil");
        var omar = new StaffMember(business.Id, "Omar Adel");
        foreach (var m in new[] { sara, omar })
        {
            m.Services.Add(service);
            m.SetHours(Enum.GetValues<DayOfWeek>().Select(d => (d, new TimeOnly(9, 0), new TimeOnly(17, 0))));
        }

        db.Businesses.Add(business);
        db.AddRange(service, sara, omar);
        await db.SaveChangesAsync();
        return new Seeded(business, service, sara, omar);
    }

    public async Task<BookResult> BookAsync(Seeded s, DateTimeOffset start, Guid? staffId, string email = "guest@example.com")
    {
        await using var db = await Dbs.OpenAsync(s.Business.Id);
        return await Bookings.BookAsync(db, s.Business,
            new BookRequest(s.Service.Id, staffId, start, new Customer("Guest Person", email, null)), CancellationToken.None);
    }

    public async Task<List<OutboxEmail>> EmailsToAsync(string address)
    {
        await using var db = await Dbs.OpenUnscopedAsync();
        return db.OutboxEmails.Where(e => e.To == address).OrderBy(e => e.CreatedAt).ToList();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}
