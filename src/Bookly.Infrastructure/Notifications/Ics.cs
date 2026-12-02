using System.Globalization;
using System.Text;
using Bookly.Domain;

namespace Bookly.Infrastructure.Notifications;

/// <summary>Minimal RFC 5545 event, enough for Google Calendar, Outlook and Apple Calendar.</summary>
public static class Ics
{
    public static string For(Booking booking, Business business, string manageUrl, DateTimeOffset now)
    {
        var cancelled = booking.Status == BookingStatus.Cancelled;
        var sb = new StringBuilder();
        Line(sb, "BEGIN:VCALENDAR");
        Line(sb, "VERSION:2.0");
        Line(sb, "PRODID:-//Bookly//Bookings//EN");
        Line(sb, "METHOD:PUBLISH");
        Line(sb, "BEGIN:VEVENT");
        Line(sb, $"UID:{booking.Id}@bookly");
        // Calendars only replace an event when SEQUENCE goes up; seconds since booking always does.
        Line(sb, $"SEQUENCE:{now.ToUnixTimeSeconds() - booking.CreatedAt.ToUnixTimeSeconds()}");
        Line(sb, $"DTSTAMP:{Utc(now)}");
        Line(sb, $"DTSTART:{Utc(booking.StartUtc)}");
        Line(sb, $"DTEND:{Utc(booking.EndUtc)}");
        Line(sb, $"SUMMARY:{Escape($"{booking.ServiceName} at {business.Name}")}");
        if (business.Address is { } address) Line(sb, $"LOCATION:{Escape(address)}");
        Line(sb, $"DESCRIPTION:{Escape($"Change or cancel: {manageUrl}")}");
        Line(sb, $"STATUS:{(cancelled ? "CANCELLED" : "CONFIRMED")}");
        Line(sb, "END:VEVENT");
        Line(sb, "END:VCALENDAR");
        return sb.ToString();
    }

    private static string Utc(DateTimeOffset t) =>
        t.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Escape(string s) => s
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace(";", "\\;", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal)
        .Replace("\r\n", "\\n", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal);

    // Lines longer than 75 octets must be folded: CRLF followed by a space.
    private static void Line(StringBuilder sb, string line)
    {
        var bytes = 0;
        foreach (var c in line)
        {
            var size = Encoding.UTF8.GetByteCount([c]);
            if (bytes + size > 75)
            {
                sb.Append("\r\n ");
                bytes = 1;
            }
            sb.Append(c);
            bytes += size;
        }
        sb.Append("\r\n");
    }
}
