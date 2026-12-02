using System.Globalization;
using Bookly.Domain;

namespace Bookly.Tests;

public class SlotTests
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static readonly Guid Sara = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Omar = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    // Monday 7 Dec 2026, Cairo is UTC+2 in winter.
    private static readonly DateOnly Monday = new(2026, 12, 7);

    private static SlotQuery Query(
        DateOnly day,
        params StaffSchedule[] staff) => new(
            Zone: Cairo,
            Day: day,
            Duration: TimeSpan.FromMinutes(30),
            Buffer: TimeSpan.Zero,
            StepMinutes: 30,
            MinNotice: TimeSpan.Zero,
            HorizonDays: 30,
            Now: new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero),
            Staff: staff);

    private static StaffSchedule Works(Guid id, DayOfWeek day, string from, string to, params Busy[] busy) =>
        new(id, [new HoursBlock(day, TimeOnly.Parse(from, CultureInfo.InvariantCulture), TimeOnly.Parse(to, CultureInfo.InvariantCulture))], busy);

    private static string[] Local(IEnumerable<Slot> slots, TimeZoneInfo zone) =>
        slots.Select(s => TimeZoneInfo.ConvertTime(s.StartUtc, zone).ToString("HH:mm", CultureInfo.InvariantCulture)).ToArray();

    [Fact]
    public void Offers_every_step_inside_opening_hours()
    {
        var slots = SlotFinder.Find(Query(Monday, Works(Sara, DayOfWeek.Monday, "09:00", "11:00")));

        Assert.Equal(["09:00", "09:30", "10:00", "10:30"], Local(slots, Cairo));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 7, 0, 0, TimeSpan.Zero), slots[0].StartUtc);
    }

    [Fact]
    public void Last_slot_must_fit_before_closing()
    {
        var q = Query(Monday, Works(Sara, DayOfWeek.Monday, "09:00", "10:00")) with { Duration = TimeSpan.FromMinutes(45), StepMinutes = 15 };

        Assert.Equal(["09:00", "09:15"], Local(SlotFinder.Find(q), Cairo));
    }

    [Fact]
    public void Nothing_on_a_day_the_staff_member_does_not_work()
    {
        var slots = SlotFinder.Find(Query(Monday, Works(Sara, DayOfWeek.Tuesday, "09:00", "17:00")));

        Assert.Empty(slots);
    }

    [Fact]
    public void Existing_booking_and_its_buffer_block_overlapping_slots()
    {
        // Booked 10:00–10:30 local with a 15 minute buffer → blocked until 10:45.
        var busy = new Busy(new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero), new(2026, 12, 7, 8, 45, 0, TimeSpan.Zero));
        var q = Query(Monday, Works(Sara, DayOfWeek.Monday, "09:00", "12:00", busy)) with { StepMinutes = 15 };

        Assert.Equal(["09:00", "09:15", "09:30", "10:45", "11:00", "11:15", "11:30"], Local(SlotFinder.Find(q), Cairo));
    }

    [Fact]
    public void Own_buffer_must_not_run_into_the_next_booking()
    {
        var busy = new Busy(new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero), new(2026, 12, 7, 8, 30, 0, TimeSpan.Zero));
        var q = Query(Monday, Works(Sara, DayOfWeek.Monday, "09:00", "10:30", busy)) with { Buffer = TimeSpan.FromMinutes(10) };

        // 09:30 + 30 min + 10 min buffer would reach into the 10:00 booking.
        Assert.Equal(["09:00"], Local(SlotFinder.Find(q), Cairo));
    }

    [Fact]
    public void Lunch_break_splits_the_day()
    {
        var staff = new StaffSchedule(Sara,
            [new(DayOfWeek.Monday, new(9, 0), new(10, 0)), new(DayOfWeek.Monday, new(13, 0), new(14, 0))], []);

        Assert.Equal(["09:00", "09:30", "13:00", "13:30"], Local(SlotFinder.Find(Query(Monday, staff)), Cairo));
    }

    [Fact]
    public void Respects_minimum_notice()
    {
        // Now is 09:10 local; two hours notice → first slot 11:30.
        var q = Query(Monday, Works(Sara, DayOfWeek.Monday, "09:00", "13:00")) with
        {
            Now = new DateTimeOffset(2026, 12, 7, 7, 10, 0, TimeSpan.Zero),
            MinNotice = TimeSpan.FromHours(2),
        };

        Assert.Equal(["11:30", "12:00", "12:30"], Local(SlotFinder.Find(q), Cairo));
    }

    [Fact]
    public void Nothing_in_the_past_or_beyond_the_horizon()
    {
        var staff = Works(Sara, DayOfWeek.Monday, "09:00", "17:00");

        Assert.Empty(SlotFinder.Find(Query(new DateOnly(2026, 11, 30), staff)));
        Assert.Empty(SlotFinder.Find(Query(Monday, staff) with { HorizonDays = 5 }));
        Assert.NotEmpty(SlotFinder.Find(Query(Monday, staff) with { HorizonDays = 6 }));
    }

    [Fact]
    public void Time_off_blocks_like_a_booking()
    {
        var off = new Busy(new(2026, 12, 7, 7, 0, 0, TimeSpan.Zero), new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero));

        var slots = SlotFinder.Find(Query(Monday, Works(Sara, DayOfWeek.Monday, "09:00", "12:00", off)));

        Assert.Equal(["11:00", "11:30"], Local(slots, Cairo));
    }

    [Fact]
    public void Anyone_gives_each_time_to_the_first_free_staff_member()
    {
        var saraBusy = new Busy(new(2026, 12, 7, 7, 0, 0, TimeSpan.Zero), new(2026, 12, 7, 7, 30, 0, TimeSpan.Zero));
        var slots = SlotFinder.Find(Query(Monday,
            Works(Sara, DayOfWeek.Monday, "09:00", "10:00", saraBusy),
            Works(Omar, DayOfWeek.Monday, "09:00", "10:00")));

        var anyone = SlotFinder.Anyone(slots);

        Assert.Equal(["09:00", "09:30"], Local(anyone, Cairo));
        Assert.Equal(Omar, anyone[0].StaffId);
        Assert.Equal(Sara, anyone[1].StaffId);
    }

    [Fact]
    public void Spring_forward_day_skips_the_missing_hour()
    {
        // Berlin, 29 Mar 2026: 02:00 jumps to 03:00.
        var day = new DateOnly(2026, 3, 29);
        var q = Query(day, Works(Sara, DayOfWeek.Sunday, "01:00", "04:00")) with
        {
            Zone = Berlin,
            Now = new DateTimeOffset(2026, 3, 20, 0, 0, 0, TimeSpan.Zero),
        };

        var slots = SlotFinder.Find(q);

        Assert.Equal(["01:00", "01:30", "03:00", "03:30"], Local(slots, Berlin));
        Assert.Equal(slots.Count, slots.Select(s => s.StartUtc).Distinct().Count());
    }

    [Fact]
    public void Fall_back_day_offers_the_repeated_hour_once()
    {
        // Berlin, 25 Oct 2026: 03:00 falls back to 02:00, so 02:00–02:59 happens twice.
        var day = new DateOnly(2026, 10, 25);
        var q = Query(day, Works(Sara, DayOfWeek.Sunday, "01:00", "04:00")) with
        {
            Zone = Berlin,
            Now = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero),
        };

        var slots = SlotFinder.Find(q);

        Assert.Equal(6, slots.Count);
        Assert.Equal(slots.Count, slots.Select(s => s.StartUtc).Distinct().Count());
        Assert.True(slots.Zip(slots.Skip(1)).All(p => p.First.StartUtc < p.Second.StartUtc));
        // 02:00 is the first (summer time) occurrence: 00:00 UTC.
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero), slots[2].StartUtc);
    }

    [Theory]
    [InlineData("Nile Dental Clinic", "nile-dental-clinic")]
    [InlineData("  Studio   Noor! ", "studio-noor")]
    [InlineData("Dr. Hany's Clinic", "dr-hany-s-clinic")]
    [InlineData("AB", "ab-shop")]
    public void Slug_from_name(string name, string slug)
    {
        Assert.Equal(slug, Slugs.From(name));
        Assert.True(Slugs.IsValid(slug));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("-abc")]
    [InlineData("abc-")]
    [InlineData("Abc")]
    [InlineData("a b c")]
    public void Invalid_slugs(string slug) => Assert.False(Slugs.IsValid(slug));
}
