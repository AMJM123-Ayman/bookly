namespace Bookly.Domain;

/// <summary>Anything owned by one business. The database layer filters on it.</summary>
public interface IBusinessOwned
{
    Guid BusinessId { get; }
}

public sealed class Service : IBusinessOwned
{
    private Service() { }

    public Service(Guid businessId, string name, int durationMinutes, decimal price)
    {
        Id = Guid.CreateVersion7();
        BusinessId = businessId;
        Update(name, null, durationMinutes, price, 0);
    }

    public Guid Id { get; private set; }
    public Guid BusinessId { get; private set; }
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }
    public int DurationMinutes { get; private set; }
    public decimal Price { get; private set; }
    /// <summary>Clean-up time after the appointment; nothing else can be booked in it.</summary>
    public int BufferMinutes { get; private set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    public List<StaffMember> Staff { get; } = [];

    public TimeSpan Duration => TimeSpan.FromMinutes(DurationMinutes);
    public TimeSpan Buffer => TimeSpan.FromMinutes(BufferMinutes);

    public void Update(string name, string? description, int durationMinutes, decimal price, int bufferMinutes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(durationMinutes, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(durationMinutes, 8 * 60);
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        ArgumentOutOfRangeException.ThrowIfNegative(bufferMinutes);

        Name = name.Trim();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        DurationMinutes = durationMinutes;
        Price = price;
        BufferMinutes = bufferMinutes;
    }
}

public sealed class StaffMember : IBusinessOwned
{
    private StaffMember() { }

    public StaffMember(Guid businessId, string name, string? title = null)
    {
        Id = Guid.CreateVersion7();
        BusinessId = businessId;
        Rename(name, title);
    }

    public Guid Id { get; private set; }
    public Guid BusinessId { get; private set; }
    public string Name { get; private set; } = "";
    public string? Title { get; private set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Their colour on the calendar, so a glance tells you whose booking it is.</summary>
    public string Color { get; private set; } = StaffColors.Palette[0];

    /// <summary>
    /// Bumped whenever a booking lands on this person's calendar. Two requests racing for the same
    /// staff member can't both save, so a slot can never be sold twice.
    /// </summary>
    public int ScheduleVersion { get; private set; }

    public List<Service> Services { get; } = [];
    public List<WorkingHours> Hours { get; } = [];

    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => p[0]));

    public void Rename(string name, string? title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
    }

    public void TouchSchedule() => ScheduleVersion++;

    /// <summary>Optional portrait shown on the calendar and the booking page.</summary>
    public string? PhotoUrl { get; private set; }

    public void SetPhoto(string? url) => PhotoUrl = WebImage.Normalize(url);

    public void SetColor(string color)
    {
        if (!HexColor.IsValid(color)) throw new ArgumentException("Use a colour like #1F8FE5.", nameof(color));
        Color = color.ToUpperInvariant();
    }

    public void SetHours(IEnumerable<(DayOfWeek Day, TimeOnly Start, TimeOnly End)> blocks)
    {
        var list = blocks.OrderBy(b => b.Day).ThenBy(b => b.Start).ToList();
        foreach (var day in list.GroupBy(b => b.Day))
        {
            var blocksOfDay = day.ToList();
            for (var i = 0; i < blocksOfDay.Count; i++)
            {
                if (blocksOfDay[i].End <= blocksOfDay[i].Start)
                    throw new ArgumentException($"{day.Key}: a block must end after it starts.");
                if (i > 0 && blocksOfDay[i].Start < blocksOfDay[i - 1].End)
                    throw new ArgumentException($"{day.Key}: blocks overlap.");
            }
        }

        Hours.Clear();
        Hours.AddRange(list.Select(b => new WorkingHours(BusinessId, Id, b.Day, b.Start, b.End)));
    }
}

public static class StaffColors
{
    /// <summary>Bright enough to tell apart, dark enough for white initials on top.</summary>
    public static readonly IReadOnlyList<string> Palette =
        ["#1F8FE5", "#E8841A", "#D8336F", "#1E9E62", "#6950F3", "#0E9F9A", "#C2410C", "#7C3AED"];

    /// <summary>The first colour nobody on the team has yet, or the next one round the wheel.</summary>
    public static string Next(IEnumerable<string> taken)
    {
        var used = taken.ToList();
        return Palette.FirstOrDefault(c => !used.Contains(c, StringComparer.OrdinalIgnoreCase)) ?? Palette[used.Count % Palette.Count];
    }
}

public sealed class WorkingHours : IBusinessOwned
{
    private WorkingHours() { }

    public WorkingHours(Guid businessId, Guid staffMemberId, DayOfWeek day, TimeOnly start, TimeOnly end)
    {
        Id = Guid.CreateVersion7();
        BusinessId = businessId;
        StaffMemberId = staffMemberId;
        Day = day;
        Start = start;
        End = end;
    }

    public Guid Id { get; private set; }
    public Guid BusinessId { get; private set; }
    public Guid StaffMemberId { get; private set; }
    public DayOfWeek Day { get; private set; }
    public TimeOnly Start { get; private set; }
    public TimeOnly End { get; private set; }
}

public sealed class TimeOff : IBusinessOwned
{
    private TimeOff() { }

    public TimeOff(Guid businessId, Guid staffMemberId, DateTimeOffset startUtc, DateTimeOffset endUtc, string? reason)
    {
        if (endUtc <= startUtc) throw new ArgumentException("Time off must end after it starts.");
        Id = Guid.CreateVersion7();
        BusinessId = businessId;
        StaffMemberId = staffMemberId;
        StartUtc = startUtc;
        EndUtc = endUtc;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    public Guid Id { get; private set; }
    public Guid BusinessId { get; private set; }
    public Guid StaffMemberId { get; private set; }
    public DateTimeOffset StartUtc { get; private set; }
    public DateTimeOffset EndUtc { get; private set; }
    public string? Reason { get; private set; }
}
