using Bookly.Domain;
using Bookly.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Bookly.Web.Account;

public sealed record SignUp(string OwnerName, string BusinessName, string Email, string Password, string TimeZoneId, string Currency);

/// <summary>Creates a business with its owner, plus one service and one staff member so the booking page works right away.</summary>
public sealed class Onboarding(BooklyDb db, UserManager<AppUser> users, TimeProvider clock)
{
    public async Task<(AppUser? User, IReadOnlyList<string> Errors)> CreateAsync(SignUp s, CancellationToken ct)
    {
        if (!TimeZones.IsKnown(s.TimeZoneId)) return (null, ["Pick a time zone from the list."]);
        if (await users.FindByEmailAsync(s.Email) is not null) return (null, ["An account with this email already exists."]);

        var now = clock.GetUtcNow();
        var business = new Business(s.BusinessName, await FreeSlugAsync(Slugs.From(s.BusinessName), ct), s.TimeZoneId, s.Currency, now)
        {
            Tagline = "Book your next visit online",
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Businesses.Add(business);
        await db.SaveChangesAsync(ct);

        var user = new AppUser { UserName = s.Email, Email = s.Email, DisplayName = s.OwnerName.Trim(), BusinessId = business.Id };
        var created = await users.CreateAsync(user, s.Password);
        if (!created.Succeeded) return (null, created.Errors.Select(e => e.Description).ToList()); // rolls back on dispose

        var service = new Service(business.Id, "First visit", 30, 0);
        var owner = new StaffMember(business.Id, s.OwnerName);
        owner.Services.Add(service);
        owner.SetHours(TimeZones.WorkWeek(s.TimeZoneId).Select(d => (d, new TimeOnly(9, 0), new TimeOnly(17, 0))));
        db.AddRange(service, owner);
        await db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);
        return (user, []);
    }

    private async Task<string> FreeSlugAsync(string slug, CancellationToken ct)
    {
        var candidate = slug;
        for (var n = 2; await db.Businesses.AnyAsync(b => b.Slug == candidate, ct); n++)
            candidate = $"{slug[..Math.Min(slug.Length, 36)]}-{n}";
        return candidate;
    }
}

public static class TimeZones
{
    public static readonly IReadOnlyList<(string Id, string Label)> Common =
    [
        ("Africa/Cairo", "Cairo"),
        ("Asia/Riyadh", "Riyadh"),
        ("Asia/Dubai", "Dubai"),
        ("Asia/Kuwait", "Kuwait"),
        ("Asia/Qatar", "Doha"),
        ("Asia/Amman", "Amman"),
        ("Europe/Istanbul", "Istanbul"),
        ("Europe/London", "London"),
        ("Europe/Berlin", "Berlin"),
        ("Europe/Paris", "Paris"),
        ("America/New_York", "New York"),
        ("America/Chicago", "Chicago"),
        ("America/Los_Angeles", "Los Angeles"),
        ("America/Toronto", "Toronto"),
        ("Asia/Karachi", "Karachi"),
        ("Asia/Kolkata", "India"),
        ("Australia/Sydney", "Sydney"),
        ("UTC", "UTC"),
    ];

    public static bool IsKnown(string id) => Common.Any(z => z.Id == id);

    /// <summary>Sunday–Thursday around the Gulf and Egypt, Monday–Friday elsewhere.</summary>
    public static IEnumerable<DayOfWeek> WorkWeek(string timeZoneId)
    {
        var sundayStart = timeZoneId is "Africa/Cairo" or "Asia/Riyadh" or "Asia/Kuwait" or "Asia/Qatar" or "Asia/Amman";
        return sundayStart
            ? [DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday]
            : [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
    }
}
