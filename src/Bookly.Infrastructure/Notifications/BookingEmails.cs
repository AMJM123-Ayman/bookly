using System.Globalization;
using System.Net;
using Bookly.Domain;

namespace Bookly.Infrastructure.Notifications;

/// <summary>Customer emails. Plain inline-styled HTML so they look the same in Gmail and Outlook.</summary>
public static class BookingEmails
{
    public const string Confirmed = "confirmed";
    public const string Rescheduled = "rescheduled";
    public const string Cancelled = "cancelled";
    public const string Reminder = "reminder";

    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    public static OutboxEmail Confirmation(Business business, Booking booking, string staffName, string manageUrl, DateTimeOffset now) =>
        Build(Confirmed, business, booking, staffName, manageUrl, now,
            subject: $"Booked: {booking.ServiceName}, {When(business, booking)}",
            heading: "You're booked in",
            intro: $"Thanks, {FirstName(booking)}. Here are the details. We've attached a calendar invite.",
            withCalendar: true);

    public static OutboxEmail Moved(Business business, Booking booking, string staffName, string manageUrl, DateTimeOffset now) =>
        Build(Rescheduled, business, booking, staffName, manageUrl, now,
            subject: $"New time: {booking.ServiceName}, {When(business, booking)}",
            heading: "Your booking has a new time",
            intro: $"Hi {FirstName(booking)}, your appointment was moved. The updated invite is attached.",
            withCalendar: true);

    public static OutboxEmail Cancellation(Business business, Booking booking, string staffName, string bookAgainUrl, DateTimeOffset now) =>
        Build(Cancelled, business, booking, staffName, bookAgainUrl, now,
            subject: $"Cancelled: {booking.ServiceName}, {When(business, booking)}",
            heading: "Your booking was cancelled",
            intro: $"Hi {FirstName(booking)}, this appointment is cancelled. Nothing else to do.",
            withCalendar: true,
            linkLabel: "Book another time");

    public static OutboxEmail Remind(Business business, Booking booking, string staffName, string manageUrl, DateTimeOffset now) =>
        Build(Reminder, business, booking, staffName, manageUrl, now,
            subject: $"Tomorrow: {booking.ServiceName} at {Time(business, booking)}",
            heading: "See you soon",
            intro: $"Hi {FirstName(booking)}, a quick reminder about your appointment.",
            withCalendar: false);

    public static string When(Business business, Booking booking) =>
        business.ToLocal(booking.StartUtc).ToString("ddd d MMM, HH:mm", En);

    private static string Time(Business business, Booking booking) =>
        business.ToLocal(booking.StartUtc).ToString("HH:mm", En);

    private static string FirstName(Booking b) => b.CustomerName.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];

    private static OutboxEmail Build(string kind, Business business, Booking booking, string staffName, string url,
        DateTimeOffset now, string subject, string heading, string intro, bool withCalendar, string linkLabel = "Change or cancel")
    {
        var local = business.ToLocal(booking.StartUtc);
        var date = local.ToString("dddd d MMMM yyyy", En);
        var time = $"{local.ToString("HH:mm", En)} – {business.ToLocal(booking.EndUtc).ToString("HH:mm", En)}";
        var accent = business.AccentColor;

        string Row(string label, string value) =>
            $"""<tr><td style="padding:6px 0;color:#6b7280;width:110px">{label}</td><td style="padding:6px 0;color:#111827">{H(value)}</td></tr>""";

        var rows = string.Concat(
            Row("Service", booking.ServiceName),
            Row("Date", date),
            Row("Time", time),
            Row("With", staffName),
            business.Address is { } a ? Row("Where", a) : "");

        var html = $"""
            <!doctype html>
            <html><body style="margin:0;background:#f4f4f5;font-family:-apple-system,Segoe UI,Roboto,Helvetica,Arial,sans-serif">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center" style="padding:32px 16px">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:520px;background:#ffffff;border-radius:12px;border:1px solid #e4e4e7">
                <tr><td style="padding:24px 28px 0;font-size:13px;color:#6b7280">{H(business.Name)}</td></tr>
                <tr><td style="padding:8px 28px 0;font-size:22px;font-weight:600;color:#111827">{H(heading)}</td></tr>
                <tr><td style="padding:8px 28px 16px;font-size:15px;line-height:1.5;color:#374151">{H(intro)}</td></tr>
                <tr><td style="padding:0 28px"><table role="presentation" width="100%" style="font-size:14px;border-top:1px solid #f0f0f2">{rows}</table></td></tr>
                <tr><td style="padding:20px 28px 28px">
                  <a href="{H(url)}" style="display:inline-block;background:{accent};color:#ffffff;text-decoration:none;font-size:14px;font-weight:600;padding:10px 16px;border-radius:8px">{H(linkLabel)}</a>
                </td></tr>
              </table>
              <p style="font-size:12px;color:#9ca3af;margin:16px 0 0">{H(business.Phone ?? "")}</p>
            </td></tr></table>
            </body></html>
            """;

        var text = $"""
            {heading}

            {intro}

            Service: {booking.ServiceName}
            Date:    {date}
            Time:    {time}
            With:    {staffName}
            {(business.Address is { } addr ? $"Where:   {addr}" : "")}

            {linkLabel}: {url}

            {business.Name}
            """;

        return new OutboxEmail(kind, booking.CustomerEmail, $"{business.Name} via Bookly", subject, html, text,
            withCalendar ? Ics.For(booking, business, url, now) : null, now);
    }

    private static string H(string s) => WebUtility.HtmlEncode(s);
}
