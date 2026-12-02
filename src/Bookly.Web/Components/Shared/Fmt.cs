using System.Globalization;
using Bookly.Domain;

namespace Bookly.Web.Components.Shared;

/// <summary>How dates, times and money look across the UI. English, 24-hour clock.</summary>
public static class Fmt
{
    public static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    public static string Money(decimal amount, string currency) =>
        amount == 0 ? "Free" : $"{currency} {amount.ToString(amount % 1 == 0 ? "N0" : "N2", En)}";

    public static string Minutes(int minutes) => minutes switch
    {
        < 60 => $"{minutes} min",
        _ when minutes % 60 == 0 => $"{minutes / 60} h",
        _ => $"{minutes / 60} h {minutes % 60} min",
    };

    public static string Time(DateTimeOffset local) => local.ToString("HH:mm", En);
    public static string Time(TimeOnly t) => t.ToString("HH:mm", En);
    public static string Day(DateOnly d) => d.ToString("ddd d MMM", En);
    public static string LongDay(DateOnly d) => d.ToString("dddd, d MMMM", En);
    public static string DayShort(DateOnly d) => d.ToString("ddd", En);
    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string When(Business b, DateTimeOffset utc)
    {
        var local = b.ToLocal(utc);
        return $"{local.ToString("ddd d MMM", En)}, {Time(local)}";
    }

    public static string Range(Business b, DateTimeOffset startUtc, DateTimeOffset endUtc) =>
        $"{Time(b.ToLocal(startUtc))} – {Time(b.ToLocal(endUtc))}";

    public static string Status(BookingStatus s) => s switch
    {
        BookingStatus.NoShow => "No-show",
        _ => s.ToString(),
    };

    public static string Initials(string name) =>
        string.Concat(name.Replace("Dr. ", "", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));

    public static string DayLetter(DayOfWeek d) => d.ToString()[..2];
}
