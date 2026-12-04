using System.Net.Mail;
using Bookly.Domain;
using Bookly.Infrastructure.Data;
using Bookly.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bookly.Infrastructure.Bookings;

public sealed record BookRequest(Guid ServiceId, Guid? StaffId, DateTimeOffset StartUtc, Customer Customer, string? IdempotencyKey = null);

public sealed record Booked(Booking Booking, string ManageToken);
public sealed record SlotTaken;
public sealed record Rejected(string Reason);

/// <summary>C# 15 union: a booking attempt either lands, loses the slot to someone else, or is invalid.</summary>
public union BookResult(Booked, SlotTaken, Rejected);

public sealed class BookingService(
    TimeProvider clock,
    BookingEvents events,
    ManageTokens tokens,
    IOptions<EmailOptions> email)
{
    private const int MaxAttempts = 3;

    public DateTimeOffset Now => clock.GetUtcNow();

    public string ManageUrl(Guid bookingId) => $"{email.Value.PublicUrl.TrimEnd('/')}/m/{tokens.For(bookingId)}";
    public string BookingPageUrl(Business business) => $"{email.Value.PublicUrl.TrimEnd('/')}/b/{business.Slug}";

    /// <summary>
    /// Free start times for one service on one local day. With a staff member: their times. Without:
    /// one entry per time, given to whoever is free and least busy that day.
    /// </summary>
    public async Task<IReadOnlyList<Slot>> FreeSlotsAsync(BooklyDb db, Business business, Guid serviceId, Guid? staffId,
        DateOnly day, CancellationToken ct, Guid? ignoreBookingId = null)
    {
        var service = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId && s.IsActive, ct);
        if (service is null) return [];

        var (slots, _) = await FindAsync(db, business, service, staffId, day, ignoreBookingId, tracking: false, ct);
        return staffId is null ? SlotFinder.Anyone(slots) : slots;
    }

    public async Task<BookResult> BookAsync(BooklyDb db, Business business, BookRequest request, CancellationToken ct)
    {
        if (Problem(request.Customer) is { } problem) return new Rejected(problem);
        if (request.IdempotencyKey is { Length: > 64 }) return new Rejected("Idempotency keys are at most 64 characters.");
        if (await AlreadyBookedAsync(db, request.IdempotencyKey, ct) is { } earlier) return earlier;

        var service = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == request.ServiceId && s.IsActive, ct);
        if (service is null) return new Rejected("That service isn't offered any more.");

        var day = business.LocalDay(request.StartUtc);
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (attempt > 0 && await AlreadyBookedAsync(db, request.IdempotencyKey, ct) is { } retried) return retried;

            var (slots, staff) = await FindAsync(db, business, service, request.StaffId, day, null, tracking: true, ct);
            if (!slots.Any(s => s.StartUtc == request.StartUtc))
                // A retry of the same request may have taken this slot a moment ago: give back its booking.
                return await AlreadyBookedAsync(db, request.IdempotencyKey, ct) ?? (BookResult)new SlotTaken();

            var chosen = staff[slots.First(s => s.StartUtc == request.StartUtc).StaffId];
            var now = Now;
            var booking = new Booking(business, service, chosen, request.StartUtc, request.Customer, now);
            if (request.IdempotencyKey is { } key) booking.UseIdempotencyKey(key);
            db.Bookings.Add(booking);
            chosen.TouchSchedule();
            db.OutboxEmails.Add(BookingEmails.Confirmation(business, booking, chosen.Name, ManageUrl(booking.Id), now));

            try
            {
                if (!await TrySaveAsync(db, ct)) continue; // someone else booked this person meanwhile: look again
            }
            catch (DbUpdateException) when (request.IdempotencyKey is not null)
            {
                // The same retried request won the race on another thread; hand back its booking.
                db.ChangeTracker.Clear();
                if (await AlreadyBookedAsync(db, request.IdempotencyKey, ct) is { } twin) return twin;
                throw;
            }

            events.Publish(new(business.Id, booking.Id, booking.StartUtc, BookingChange.Created));
            return new Booked(booking, tokens.For(booking.Id));
        }
        return await AlreadyBookedAsync(db, request.IdempotencyKey, ct) ?? (BookResult)new SlotTaken();
    }

    public async Task<BookResult> RescheduleAsync(BooklyDb db, Business business, Guid bookingId, DateTimeOffset startUtc,
        Guid? staffId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct);
            if (booking is null) return new Rejected("Booking not found.");
            if (!booking.CanCancel(Now)) return new Rejected("Only upcoming bookings can be moved.");

            var service = await db.Services.AsNoTracking().FirstAsync(s => s.Id == booking.ServiceId, ct);
            var (slots, staff) = await FindAsync(db, business, service, staffId, business.LocalDay(startUtc), booking.Id, tracking: true, ct);

            var options = slots.Where(s => s.StartUtc == startUtc).ToList();
            if (options.Count == 0) return new SlotTaken();

            // Keep the same person when they're free at the new time.
            var slot = options.FirstOrDefault(s => s.StaffId == booking.StaffMemberId, options[0]);
            var chosen = staff[slot.StaffId];
            booking.MoveTo(chosen.Id, startUtc, service.Buffer);
            chosen.TouchSchedule();
            db.OutboxEmails.Add(BookingEmails.Moved(business, booking, chosen.Name, ManageUrl(booking.Id), Now));

            if (!await TrySaveAsync(db, ct)) continue;

            events.Publish(new(business.Id, booking.Id, booking.StartUtc, BookingChange.Moved));
            return new Booked(booking, tokens.For(booking.Id));
        }
        return new SlotTaken();
    }

    public async Task<bool> CancelAsync(BooklyDb db, Business business, Guid bookingId, CancellationToken ct)
    {
        var booking = await db.Bookings.Include(b => b.StaffMember).FirstOrDefaultAsync(b => b.Id == bookingId, ct);
        if (booking is null || !booking.Cancel(Now)) return false;

        db.OutboxEmails.Add(BookingEmails.Cancellation(business, booking, booking.StaffMember!.Name, BookingPageUrl(business), Now));
        await db.SaveChangesAsync(ct);

        events.Publish(new(business.Id, booking.Id, booking.StartUtc, BookingChange.Cancelled));
        return true;
    }

    public async Task<bool> CloseAsync(BooklyDb db, Business business, Guid bookingId, BookingStatus outcome, CancellationToken ct)
    {
        var booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct);
        if (booking is null) return false;

        var changed = outcome switch
        {
            BookingStatus.Completed => booking.Complete(Now),
            BookingStatus.NoShow => booking.MarkNoShow(Now),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Use CancelAsync to cancel."),
        };
        if (!changed) return false;

        await db.SaveChangesAsync(ct);
        events.Publish(new(business.Id, booking.Id, booking.StartUtc, BookingChange.Updated));
        return true;
    }

    /// <summary>
    /// Looks a customer's link up across all businesses. The token is signed, so it can only point to the
    /// booking it was made for.
    /// </summary>
    public async Task<(Booking Booking, Business Business)?> FindByTokenAsync(BooklyDb db, string token, CancellationToken ct)
    {
        if (!tokens.TryRead(token, out var id)) return null;

        var booking = await db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .Include(b => b.StaffMember)
            .FirstOrDefaultAsync(b => b.Id == id, ct);
        if (booking is null) return null;

        var business = await db.Businesses.AsNoTracking().FirstAsync(b => b.Id == booking.BusinessId, ct);
        return (booking, business);
    }

    private async Task<Booked?> AlreadyBookedAsync(BooklyDb db, string? key, CancellationToken ct)
    {
        if (key is null) return null;
        var booking = await db.Bookings.AsNoTracking().Include(b => b.StaffMember).FirstOrDefaultAsync(b => b.IdempotencyKey == key, ct);
        return booking is null ? null : new Booked(booking, tokens.For(booking.Id));
    }

    public static string? Problem(Customer c)
    {
        if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Trim().Length < 2) return "Please enter your name.";
        if (c.Name.Length > 80) return "That name is too long.";
        if (c.Email.Length > 256 || !MailAddress.TryCreate(c.Email.Trim(), out var address) || !address.Host.Contains('.', StringComparison.Ordinal))
            return "Please enter a valid email address.";
        if (c.Phone is { Length: > 40 }) return "That phone number is too long.";
        if (c.Notes is { Length: > 500 }) return "Notes can be up to 500 characters.";
        return null;
    }

    /// <summary>
    /// Free start times per day for a date range, in one round of queries. The booking page uses it to show
    /// which days of the month still have room.
    /// </summary>
    public async Task<Dictionary<DateOnly, int>> FreeDaysAsync(BooklyDb db, Business business, Guid serviceId, Guid? staffId,
        DateOnly first, DateOnly last, CancellationToken ct, Guid? ignoreBookingId = null)
    {
        var counts = new Dictionary<DateOnly, int>();
        var service = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId && s.IsActive, ct);
        var schedule = service is null ? null : await LoadScheduleAsync(db, service, staffId, first, last, ignoreBookingId, tracking: false, ct);

        for (var d = first; d <= last; d = d.AddDays(1))
        {
            if (schedule is null) { counts[d] = 0; continue; }
            var slots = SlotsOn(business, service!, schedule, d);
            counts[d] = (staffId is null ? SlotFinder.Anyone(slots) : slots).Count;
        }
        return counts;
    }

    private async Task<(IReadOnlyList<Slot> Slots, Dictionary<Guid, StaffMember> Staff)> FindAsync(
        BooklyDb db, Business business, Service service, Guid? staffId, DateOnly day, Guid? ignoreBookingId,
        bool tracking, CancellationToken ct)
    {
        var schedule = await LoadScheduleAsync(db, service, staffId, day, day, ignoreBookingId, tracking, ct);
        return schedule is null ? ([], []) : (SlotsOn(business, service, schedule, day), schedule.Staff.ToDictionary(s => s.Id));
    }

    private sealed record Taken(Guid StaffId, DateTimeOffset StartUtc, DateTimeOffset EndUtc, bool IsBooking);

    private sealed record Schedule(List<StaffMember> Staff, List<Taken> Taken);

    private static async Task<Schedule?> LoadScheduleAsync(BooklyDb db, Service service, Guid? staffId, DateOnly first, DateOnly last,
        Guid? ignoreBookingId, bool tracking, CancellationToken ct)
    {
        var staffQuery = db.Staff.Include(s => s.Hours)
            .Where(s => s.IsActive && s.Services.Any(x => x.Id == service.Id));
        if (staffId is { } only) staffQuery = staffQuery.Where(s => s.Id == only);
        if (!tracking) staffQuery = staffQuery.AsNoTracking();

        var staff = await staffQuery.OrderBy(s => s.Name).ToListAsync(ct);
        if (staff.Count == 0) return null;

        // Wide enough to catch anything touching these local days in any time zone.
        var from = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);
        var to = new DateTimeOffset(last.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(2);
        var ids = staff.Select(s => s.Id).ToList();

        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => ids.Contains(b.StaffMemberId) && b.Status == BookingStatus.Confirmed
                        && b.StartUtc < to && b.BlockedUntilUtc > from && b.Id != ignoreBookingId)
            .Select(b => new Taken(b.StaffMemberId, b.StartUtc, b.BlockedUntilUtc, true))
            .ToListAsync(ct);
        var timeOff = await db.TimeOff.AsNoTracking()
            .Where(t => ids.Contains(t.StaffMemberId) && t.StartUtc < to && t.EndUtc > from)
            .Select(t => new Taken(t.StaffMemberId, t.StartUtc, t.EndUtc, false))
            .ToListAsync(ct);

        return new Schedule(staff, [.. bookings, .. timeOff]);
    }

    private IReadOnlyList<Slot> SlotsOn(Business business, Service service, Schedule schedule, DateOnly day)
    {
        // "Anyone": the person with the fewest bookings that day gets offered first.
        var staffSchedules = schedule.Staff
            .OrderBy(s => schedule.Taken.Count(t => t.IsBooking && t.StaffId == s.Id && business.LocalDay(t.StartUtc) == day))
            .Select(s => new StaffSchedule(
                s.Id,
                s.Hours.Select(h => new HoursBlock(h.Day, h.Start, h.End)).ToList(),
                schedule.Taken.Where(t => t.StaffId == s.Id).Select(t => new Busy(t.StartUtc, t.EndUtc)).ToList()))
            .ToList();

        return SlotFinder.Find(new SlotQuery(
            business.Zone, day, service.Duration, service.Buffer, business.SlotStepMinutes,
            TimeSpan.FromMinutes(business.MinNoticeMinutes), business.HorizonDays, Now, staffSchedules));
    }
    private static async Task<bool> TrySaveAsync(BooklyDb db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
