using System.ComponentModel.DataAnnotations;
using Bookly.Domain;
using Bookly.Infrastructure.Bookings;
using Bookly.Infrastructure.Data;
using Bookly.Infrastructure.Notifications;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Bookly.Web.Api;

public sealed record BusinessDto(string Name, string Slug, string? Tagline, string? Address, string? Phone, string TimeZone, string Currency);
public sealed record ServiceDto(Guid Id, string Name, string? Description, int DurationMinutes, decimal Price, IReadOnlyList<StaffDto> Staff);
public sealed record StaffDto(Guid Id, string Name, string? Title, string Color);
public sealed record TimeDto(DateTimeOffset Start, string Local, Guid StaffId);

public sealed record CreateBookingDto(
    Guid ServiceId,
    Guid? StaffId,
    DateTimeOffset Start,
    [Required, StringLength(80, MinimumLength = 2)] string Name,
    [Required, EmailAddress, StringLength(256)] string Email,
    [StringLength(40)] string? Phone,
    [StringLength(500)] string? Notes);

public sealed record BookingDto(Guid Id, string Status, string Service, string Staff, DateTimeOffset Start, DateTimeOffset End,
    string Business, string BusinessSlug, string? ManageToken);

/// <summary>
/// The endpoints a website widget or mobile app needs: browse services, see free times, book, look up and
/// cancel with the customer's token. Everything is read through a context pinned to one business.
/// </summary>
public static class PublicApi
{
    public const string BookingPolicy = "booking";

    public static void MapPublicApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").WithTags("Public API");

        api.MapGet("/businesses/{slug}", GetBusiness);
        api.MapGet("/businesses/{slug}/services", GetServices);
        api.MapGet("/businesses/{slug}/availability", GetAvailability);
        api.MapPost("/businesses/{slug}/bookings", CreateBooking).RequireRateLimiting(BookingPolicy);
        api.MapGet("/bookings/{token}", GetBooking);
        api.MapDelete("/bookings/{token}", CancelBooking).RequireRateLimiting(BookingPolicy);

        // "Add to calendar" on the confirmation screen and the manage page.
        app.MapGet("/m/{token}/invite.ics", DownloadInvite).ExcludeFromDescription();
    }

    private static async Task<Results<FileContentHttpResult, NotFound>> DownloadInvite(
        string token, TenantDb dbs, BookingService bookings, CancellationToken ct)
    {
        await using var db = await dbs.OpenUnscopedAsync(ct);
        if (await bookings.FindByTokenAsync(db, token, ct) is not (var booking, var business)) return TypedResults.NotFound();

        var ics = Ics.For(booking, business, bookings.ManageUrl(booking.Id), bookings.Now);
        var name = $"{business.Slug}-{booking.StartUtc.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture)}.ics";
        return TypedResults.File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", name);
    }

    private static async Task<Results<Ok<BusinessDto>, NotFound>> GetBusiness(string slug, TenantDb dbs, CancellationToken ct)
    {
        await using var db = await dbs.OpenUnscopedAsync(ct);
        var b = await db.Businesses.AsNoTracking().FirstOrDefaultAsync(x => x.Slug == slug, ct);
        return b is null ? TypedResults.NotFound() : TypedResults.Ok(ToDto(b));
    }

    private static async Task<Results<Ok<List<ServiceDto>>, NotFound>> GetServices(string slug, TenantDb dbs, CancellationToken ct)
    {
        if (await OpenAsync(dbs, slug, ct) is not (var db, _)) return TypedResults.NotFound();
        await using (db)
        {
            var services = await db.Services.AsNoTracking()
                .Where(s => s.IsActive)
                .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
                .Select(s => new ServiceDto(s.Id, s.Name, s.Description, s.DurationMinutes, s.Price,
                    s.Staff.Where(m => m.IsActive).OrderBy(m => m.Name).Select(m => new StaffDto(m.Id, m.Name, m.Title, m.Color)).ToList()))
                .ToListAsync(ct);
            return TypedResults.Ok(services);
        }
    }

    private static async Task<Results<Ok<List<TimeDto>>, NotFound>> GetAvailability(
        string slug, Guid serviceId, DateOnly date, Guid? staffId, TenantDb dbs, BookingService bookings, CancellationToken ct)
    {
        if (await OpenAsync(dbs, slug, ct) is not (var db, var business)) return TypedResults.NotFound();
        await using (db)
        {
            var slots = await bookings.FreeSlotsAsync(db, business, serviceId, staffId, date, ct);
            return TypedResults.Ok(slots
                .Select(s => new TimeDto(s.StartUtc, business.ToLocal(s.StartUtc).ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture), s.StaffId))
                .ToList());
        }
    }

    private static async Task<Results<Created<BookingDto>, NotFound, ProblemHttpResult, ValidationProblem>> CreateBooking(
        string slug, CreateBookingDto body, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        TenantDb dbs, BookingService bookings, CancellationToken ct)
    {
        if (await OpenAsync(dbs, slug, ct) is not (var db, var business)) return TypedResults.NotFound();
        await using (db)
        {
            var request = new BookRequest(body.ServiceId, body.StaffId, body.Start,
                new Customer(body.Name, body.Email, body.Phone, body.Notes), idempotencyKey);

            var result = await bookings.BookAsync(db, business, request, ct);
            return result switch
            {
                Booked b => TypedResults.Created($"/api/v1/bookings/{b.ManageToken}", ToDto(b.Booking, business, b.ManageToken)),
                SlotTaken => TypedResults.Problem(title: "Slot taken", detail: "That time was just booked by someone else. Pick another one.", statusCode: StatusCodes.Status409Conflict),
                Rejected r => TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["booking"] = [r.Reason] }),
            };
        }
    }

    private static async Task<Results<Ok<BookingDto>, NotFound>> GetBooking(string token, TenantDb dbs, BookingService bookings, CancellationToken ct)
    {
        await using var db = await dbs.OpenUnscopedAsync(ct);
        return await bookings.FindByTokenAsync(db, token, ct) is (var booking, var business)
            ? TypedResults.Ok(ToDto(booking, business, null))
            : TypedResults.NotFound();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> CancelBooking(
        string token, TenantDb dbs, BookingService bookings, CancellationToken ct)
    {
        Business business;
        Guid bookingId;
        await using (var lookup = await dbs.OpenUnscopedAsync(ct))
        {
            if (await bookings.FindByTokenAsync(lookup, token, ct) is not (var booking, var b)) return TypedResults.NotFound();
            (business, bookingId) = (b, booking.Id);
        }

        await using var db = await dbs.OpenAsync(business.Id, ct);
        return await bookings.CancelAsync(db, business, bookingId, ct)
            ? TypedResults.NoContent()
            : TypedResults.Problem(title: "Can't cancel", detail: "This booking has already started, ended or been cancelled.", statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task<(BooklyDb Db, Business Business)?> OpenAsync(TenantDb dbs, string slug, CancellationToken ct)
    {
        var db = await dbs.OpenUnscopedAsync(ct);
        var business = await db.Businesses.AsNoTracking().FirstOrDefaultAsync(b => b.Slug == slug, ct);
        if (business is null)
        {
            await db.DisposeAsync();
            return null;
        }
        db.TenantId = business.Id;
        return (db, business);
    }

    private static BusinessDto ToDto(Business b) => new(b.Name, b.Slug, b.Tagline, b.Address, b.Phone, b.TimeZoneId, b.Currency);

    private static BookingDto ToDto(Booking b, Business business, string? token) => new(
        b.Id, b.Status.ToString(), b.ServiceName, b.StaffMember?.Name ?? "", b.StartUtc, b.EndUtc,
        business.Name, business.Slug, token);
}
