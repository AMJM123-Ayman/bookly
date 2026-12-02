namespace Bookly.Domain;

public readonly record struct HoursBlock(DayOfWeek Day, TimeOnly Start, TimeOnly End);

/// <summary>A stretch of a staff member's calendar that is taken (booking incl. buffer, or time off).</summary>
public readonly record struct Busy(DateTimeOffset StartUtc, DateTimeOffset EndUtc);

public sealed record StaffSchedule(Guid StaffId, IReadOnlyList<HoursBlock> Hours, IReadOnlyList<Busy> Busy);

public sealed record SlotQuery(
    TimeZoneInfo Zone,
    DateOnly Day,
    TimeSpan Duration,
    TimeSpan Buffer,
    int StepMinutes,
    TimeSpan MinNotice,
    int HorizonDays,
    DateTimeOffset Now,
    IReadOnlyList<StaffSchedule> Staff);

public readonly record struct Slot(DateTimeOffset StartUtc, Guid StaffId);

public static class SlotFinder
{
    /// <summary>
    /// Every bookable start time on <see cref="SlotQuery.Day"/> for every staff member, ordered by time and
    /// then by the order staff were given in. Opening hours are wall-clock times in the business's zone, so on
    /// daylight-saving days the missing hour offers nothing and the repeated hour is offered once.
    /// </summary>
    public static IReadOnlyList<Slot> Find(SlotQuery q)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(q.StepMinutes, 5);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(q.Now, q.Zone).DateTime);
        if (q.Day < today || q.Day > today.AddDays(q.HorizonDays)) return [];

        var earliest = q.Now + q.MinNotice;
        var step = TimeSpan.FromMinutes(q.StepMinutes);
        var slots = new List<(Slot Slot, int StaffOrder)>();

        for (var order = 0; order < q.Staff.Count; order++)
        {
            var staff = q.Staff[order];
            foreach (var block in staff.Hours.Where(h => h.Day == q.Day.DayOfWeek))
            {
                var blockEnd = q.Day.ToDateTime(block.End);
                for (var local = q.Day.ToDateTime(block.Start); local + q.Duration <= blockEnd; local += step)
                {
                    if (ToUtc(local, q.Zone) is not { } start || start < earliest) continue;

                    var blockedUntil = start + q.Duration + q.Buffer;
                    if (staff.Busy.Any(b => start < b.EndUtc && b.StartUtc < blockedUntil)) continue;

                    slots.Add((new Slot(start, staff.StaffId), order));
                }
            }
        }

        return slots
            .OrderBy(s => s.Slot.StartUtc)
            .ThenBy(s => s.StaffOrder)
            .Select(s => s.Slot)
            .ToList();
    }

    /// <summary>One slot per start time, given to the first staff member free at that time.</summary>
    public static IReadOnlyList<Slot> Anyone(IReadOnlyList<Slot> slots) =>
        slots.DistinctBy(s => s.StartUtc).ToList();

    /// <summary>
    /// Wall-clock time to UTC. Null when the time doesn't exist (clocks jump forward). When it exists twice
    /// (clocks fall back) the first occurrence wins.
    /// </summary>
    public static DateTimeOffset? ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) return null;

        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
