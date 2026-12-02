namespace Bookly.Domain;

public enum BookingStatus { Confirmed, Cancelled, Completed, NoShow }

public sealed class Booking : IBusinessOwned
{
    private Booking() { }

    public Booking(Business business, Service service, StaffMember staff, DateTimeOffset startUtc,
        Customer customer, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        BusinessId = business.Id;
        ServiceId = service.Id;
        ServiceName = service.Name;
        Price = service.Price;
        StaffMemberId = staff.Id;
        CustomerName = customer.Name.Trim();
        CustomerEmail = customer.Email.Trim();
        CustomerPhone = string.IsNullOrWhiteSpace(customer.Phone) ? null : customer.Phone.Trim();
        Notes = string.IsNullOrWhiteSpace(customer.Notes) ? null : customer.Notes.Trim();
        CreatedAt = now;
        Place(staff.Id, startUtc, service.Duration, service.Buffer);
    }

    public Guid Id { get; private set; }
    public Guid BusinessId { get; private set; }
    public Guid ServiceId { get; private set; }
    public Guid StaffMemberId { get; private set; }

    // Copied at booking time so later price or name edits don't rewrite history.
    public string ServiceName { get; private set; } = "";
    public decimal Price { get; private set; }

    public DateTimeOffset StartUtc { get; private set; }
    public DateTimeOffset EndUtc { get; private set; }
    /// <summary>End plus the service's buffer: the calendar is blocked until here.</summary>
    public DateTimeOffset BlockedUntilUtc { get; private set; }

    public string CustomerName { get; private set; } = "";
    public string CustomerEmail { get; private set; } = "";
    public string? CustomerPhone { get; private set; }
    public string? Notes { get; private set; }

    public BookingStatus Status { get; private set; } = BookingStatus.Confirmed;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public DateTimeOffset? ReminderQueuedAt { get; private set; }

    /// <summary>
    /// Sent by API clients so a retried request (flaky network, double tap) returns the first booking
    /// instead of making a second one.
    /// </summary>
    public string? IdempotencyKey { get; private set; }

    public Service? Service { get; private set; }
    public StaffMember? StaffMember { get; private set; }

    public bool IsActive => Status == BookingStatus.Confirmed;
    public TimeSpan Duration => EndUtc - StartUtc;

    public bool Overlaps(DateTimeOffset startUtc, DateTimeOffset blockedUntilUtc) =>
        IsActive && startUtc < BlockedUntilUtc && StartUtc < blockedUntilUtc;

    public bool CanCancel(DateTimeOffset now) => Status == BookingStatus.Confirmed && StartUtc > now;
    public bool CanClose(DateTimeOffset now) => Status == BookingStatus.Confirmed && StartUtc <= now;

    public bool Cancel(DateTimeOffset now)
    {
        if (!CanCancel(now)) return false;
        Status = BookingStatus.Cancelled;
        CancelledAt = now;
        return true;
    }

    public bool Complete(DateTimeOffset now)
    {
        if (!CanClose(now)) return false;
        Status = BookingStatus.Completed;
        return true;
    }

    public bool MarkNoShow(DateTimeOffset now)
    {
        if (!CanClose(now)) return false;
        Status = BookingStatus.NoShow;
        return true;
    }

    public void MoveTo(Guid staffId, DateTimeOffset startUtc, TimeSpan buffer)
    {
        if (!IsActive) throw new InvalidOperationException("Only confirmed bookings can be moved.");
        Place(staffId, startUtc, Duration, buffer);
        ReminderQueuedAt = null;
    }

    public void MarkReminderQueued(DateTimeOffset now) => ReminderQueuedAt = now;

    public void UseIdempotencyKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length > 64) throw new ArgumentException("Idempotency keys are at most 64 characters.", nameof(key));
        IdempotencyKey = key;
    }

    private void Place(Guid staffId, DateTimeOffset startUtc, TimeSpan duration, TimeSpan buffer)
    {
        StaffMemberId = staffId;
        StartUtc = startUtc.ToUniversalTime();
        EndUtc = StartUtc + duration;
        BlockedUntilUtc = EndUtc + buffer;
    }
}

public sealed record Customer(string Name, string Email, string? Phone, string? Notes = null);
