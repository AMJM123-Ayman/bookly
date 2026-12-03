using System.Text;
using System.Text.RegularExpressions;

namespace Bookly.Domain;

public sealed class Business
{
    private Business() { }

    public Business(string name, string slug, string timeZoneId, string currency, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        Rename(name);
        ChangeSlug(slug);
        ChangeTimeZone(timeZoneId);
        SetCurrency(currency);
        CreatedAt = now;
    }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Slug { get; private set; } = "";
    public string TimeZoneId { get; private set; } = "UTC";
    public string Currency { get; private set; } = "USD";
    /// <summary>Brand colour for the public page and emails, as #RRGGBB.</summary>
    public string AccentColor { get; private set; } = "#0F766E";
    public string? Tagline { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }

    /// <summary>Customers can't book closer to "now" than this.</summary>
    public int MinNoticeMinutes { get; set; } = 120;
    /// <summary>How many days ahead the booking page shows.</summary>
    public int HorizonDays { get; set; } = 30;
    /// <summary>Distance between offered start times.</summary>
    public int SlotStepMinutes { get; set; } = 15;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Photo across the top of the booking page.</summary>
    public string? CoverUrl { get; private set; }

    public void SetCover(string? url) => CoverUrl = WebImage.Normalize(url);

    public TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    public void ChangeSlug(string slug)
    {
        if (!Slugs.IsValid(slug)) throw new ArgumentException($"'{slug}' is not a valid link name.", nameof(slug));
        Slug = slug;
    }

    public void ChangeTimeZone(string timeZoneId)
    {
        // Throws for unknown ids, so a typo can't reach the database.
        _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        TimeZoneId = timeZoneId;
    }

    public void SetCurrency(string currency)
    {
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetter))
            throw new ArgumentException("Use a three-letter currency code like EGP.", nameof(currency));
        Currency = currency.ToUpperInvariant();
    }

    public void SetAccent(string color)
    {
        if (!HexColor.IsValid(color)) throw new ArgumentException("Use a colour like #0F766E.", nameof(color));
        AccentColor = color.ToUpperInvariant();
    }

    public DateTimeOffset ToLocal(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Zone);

    public DateOnly LocalDay(DateTimeOffset utc) => DateOnly.FromDateTime(ToLocal(utc).DateTime);
}

/// <summary>Image links go straight into img tags, so only absolute https URLs are kept.</summary>
public static class WebImage
{
    public static string? Normalize(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.AbsoluteUri.Length > 500)
            throw new ArgumentException("Use a full https:// link to an image.", nameof(url));
        return uri.AbsoluteUri;
    }
}

/// <summary>Colours end up in inline CSS and email HTML, so only plain #RRGGBB is accepted.</summary>
public static partial class HexColor
{
    public static bool IsValid(string? color) => color is not null && Pattern().IsMatch(color);

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Pattern();
}

public static partial class Slugs
{
    public static bool IsValid(string? slug) => slug is not null && Pattern().IsMatch(slug);

    /// <summary>"Nile Dental Clinic" → "nile-dental-clinic".</summary>
    public static string From(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name.Trim().ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        if (slug.Length > 40) slug = slug[..40].TrimEnd('-');
        return slug.Length >= 3 ? slug : $"{slug}-shop".TrimStart('-');
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{1,38})[a-z0-9]$")]
    private static partial Regex Pattern();
}
