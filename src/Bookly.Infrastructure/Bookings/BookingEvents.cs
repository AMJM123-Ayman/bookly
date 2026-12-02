using Microsoft.Extensions.Logging;

namespace Bookly.Infrastructure.Bookings;

public enum BookingChange { Created, Moved, Cancelled, Updated }

public sealed record BookingChanged(Guid BusinessId, Guid BookingId, DateTimeOffset StartUtc, BookingChange Change);

/// <summary>
/// In-process feed of booking changes. Open dashboards and booking pages subscribe to refresh themselves.
/// Fine for one app instance; several would need a backplane (Redis, Postgres LISTEN) behind this class.
/// </summary>
public sealed partial class BookingEvents(ILogger<BookingEvents> log)
{
    public event Action<BookingChanged>? Changed;

    public void Publish(BookingChanged change)
    {
        if (Changed is null) return;
        // One broken subscriber (e.g. a closed browser tab) must not fail the booking that triggered this.
        foreach (var handler in Changed.GetInvocationList().Cast<Action<BookingChanged>>())
        {
            try { handler(change); }
            catch (Exception ex) { LogSubscriberFailed(ex); }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "A booking subscriber threw")]
    private partial void LogSubscriberFailed(Exception ex);
}
