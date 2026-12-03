using Bookly.Domain;
using Bookly.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bookly.Web.Demo;

public sealed class DemoOptions
{
    public bool Enabled { get; set; }
}

/// <summary>
/// Two sample businesses with a month of bookings around today, so the dashboard and booking pages have
/// something real to show. Runs only on an empty database with Demo:Enabled.
/// </summary>
public static class DemoData
{
    public const string OwnerEmail = "demo@bookly.dev";

    private static readonly string[] FirstNames =
        ["Mariam", "Omar", "Youssef", "Nour", "Salma", "Karim", "Hana", "Ahmed", "Laila", "Mostafa", "Farida", "Ziad",
         "Malak", "Hassan", "Jana", "Adam", "Rana", "Tarek", "Dina", "Seif", "Aya", "Khaled", "Habiba", "Amr"];
    private static readonly string[] LastNames =
        ["Hassan", "Mahmoud", "Ibrahim", "Fathy", "Saeed", "Adel", "Nabil", "Kamal", "Samir", "Ezzat", "Mansour", "Gamal"];

    public static async Task SeedAsync(IServiceProvider services)
    {
        if (!services.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled) return;

        var db = services.GetRequiredService<BooklyDb>();
        if (await db.Businesses.AnyAsync()) return;

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var random = new Random(7);

        var clinic = new Business("Nile Dental Clinic", "nile-dental-clinic", "Africa/Cairo", "EGP", now)
        {
            Tagline = "Family dentistry in Zamalek",
            Address = "14 Hassan Sabry St, Zamalek, Cairo",
            Phone = "+20 2 2735 1180",
        };
        clinic.SetAccent("#0F766E");
        clinic.SetCover(Unsplash("1704455306251-b4634215d98f", 1800, 520));

        var studio = new Business("Studio Noor", "studio-noor", "Africa/Cairo", "EGP", now)
        {
            Tagline = "Hair, colour and nails in New Cairo",
            Address = "Point 90 Mall, New Cairo",
            Phone = "+20 10 0123 4477",
            SlotStepMinutes = 30,
        };
        studio.SetAccent("#BE185D");
        studio.SetCover(Unsplash("1600948836101-f9ffda59d250", 1800, 520));
        db.Businesses.AddRange(clinic, studio);

        var clinicServices = new[]
        {
            Service(clinic, "Check-up & cleaning", 45, 650, 10, "Exam, scaling and polish."),
            Service(clinic, "Consultation", 30, 400, 0, "First visit or second opinion."),
            Service(clinic, "Filling", 60, 1200, 15, "Tooth-coloured composite filling."),
            Service(clinic, "Teeth whitening", 90, 3500, 15, "In-chair whitening, one session."),
        };
        var clinicStaff = new[]
        {
            Staff(clinic, "Dr. Salma Adel", "Dentist", "#D8336F", "1659353888906-adb3e0041693", clinicServices, (9, 0, 13, 0), (14, 0, 18, 0)),
            Staff(clinic, "Dr. Karim Fathy", "Dentist", "#E8841A", "1612349317150-e413f6a5b16d", clinicServices, (12, 0, 20, 0)),
            Staff(clinic, "Dr. Hana Mansour", "Orthodontist", "#1F8FE5", "1594824476967-48c8b964273f", clinicServices[..2], (10, 0, 16, 0)),
        };

        var studioServices = new[]
        {
            Service(studio, "Haircut & blow-dry", 60, 700, 0, null),
            Service(studio, "Colour", 120, 2200, 15, "Full colour, includes toner."),
            Service(studio, "Manicure", 45, 350, 0, null),
        };
        var studioStaff = new[]
        {
            Staff(studio, "Rana Gamal", "Senior stylist", "#6950F3", "1614204424926-196a80bf0be8", studioServices[..2], (11, 0, 19, 0)),
            Staff(studio, "Aya Samir", "Nail artist", "#0E9F9A", "1634510979979-4be6881d31bb", studioServices[2..], (12, 0, 20, 0)),
        };

        db.Services.AddRange(clinicServices.Concat(studioServices));
        db.Staff.AddRange(clinicStaff.Concat(studioStaff));

        db.Bookings.AddRange(Bookings(clinic, clinicStaff, clinicServices, now, random));
        db.Bookings.AddRange(Bookings(studio, studioStaff, studioServices, now, random));

        var leave = clinicStaff[1];
        var leaveDay = clinic.LocalDay(now).AddDays(9);
        db.TimeOff.Add(new TimeOff(clinic.Id, leave.Id,
            SlotFinder.ToUtc(leaveDay.ToDateTime(new TimeOnly(0, 0)), clinic.Zone)!.Value,
            SlotFinder.ToUtc(leaveDay.AddDays(1).ToDateTime(new TimeOnly(0, 0)), clinic.Zone)!.Value,
            "Conference"));

        await db.SaveChangesAsync();

        var users = services.GetRequiredService<UserManager<AppUser>>();
        await users.CreateAsync(
            new AppUser { UserName = OwnerEmail, Email = OwnerEmail, EmailConfirmed = true, DisplayName = "Salma Adel", BusinessId = clinic.Id },
            "demo-password-" + Guid.NewGuid().ToString("N")[..8]); // signs in through /account/demo only
    }

    // Free-to-use photos from unsplash.com, sized by their image CDN.
    private static string Unsplash(string id, int w, int h) => $"https://images.unsplash.com/photo-{id}?w={w}&h={h}&fit=crop&q=80";

    private static Service Service(Business b, string name, int minutes, decimal price, int buffer, string? description)
    {
        var s = new Service(b.Id, name, minutes, price);
        s.Update(name, description, minutes, price, buffer);
        return s;
    }

    private static StaffMember Staff(Business b, string name, string title, string color, string photo, Service[] services, params (int H1, int M1, int H2, int M2)[] blocks)
    {
        var m = new StaffMember(b.Id, name, title);
        m.SetColor(color);
        m.SetPhoto(Unsplash(photo, 240, 240) + "&crop=faces");
        m.Services.AddRange(services);
        var days = new[] { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };
        m.SetHours(days.SelectMany(d => blocks.Select(x => (d, new TimeOnly(x.H1, x.M1), new TimeOnly(x.H2, x.M2)))));
        return m;
    }

    private static DateTime RoundUp(DateTime t, int stepMinutes)
    {
        var step = TimeSpan.FromMinutes(stepMinutes).Ticks;
        return new DateTime((t.Ticks + step - 1) / step * step, t.Kind);
    }

    /// <summary>Walks each working block and fills roughly half of it, two weeks back and two weeks ahead.</summary>
    private static IEnumerable<Booking> Bookings(Business business, StaffMember[] staff, Service[] services, DateTimeOffset now, Random random)
    {
        var today = business.LocalDay(now);
        for (var offset = -14; offset <= 14; offset++)
        {
            var day = today.AddDays(offset);
            // Busier today and in the next few days, quieter further out.
            var fill = offset switch { < 0 => 0.6, 0 => 0.7, <= 3 => 0.55, _ => 0.3 };

            foreach (var member in staff)
            {
                foreach (var block in member.Hours.Where(h => h.Day == day.DayOfWeek))
                {
                    var t = day.ToDateTime(block.Start);
                    var end = day.ToDateTime(block.End);
                    while (true)
                    {
                        var service = member.Services[random.Next(member.Services.Count)];
                        if (t + service.Duration > end) break;
                        if (random.NextDouble() > fill)
                        {
                            t = t.AddMinutes(30);
                            continue;
                        }

                        var start = SlotFinder.ToUtc(t, business.Zone)!.Value;
                        var bookedAt = start.AddDays(-random.Next(1, 12)).AddHours(-random.Next(0, 10));
                        if (bookedAt > now) bookedAt = now.AddHours(-random.Next(2, 240));
                        var name = $"{FirstNames[random.Next(FirstNames.Length)]} {LastNames[random.Next(LastNames.Length)]}";
                        var email = $"{name.Replace(' ', '.').ToLowerInvariant()}@example.com";
                        var booking = new Booking(business, service, member, start,
                            new Customer(name, email, $"+20 10 {random.Next(1000, 9999)} {random.Next(1000, 9999)}"), bookedAt);

                        var roll = random.NextDouble();
                        if (start < now)
                        {
                            if (roll < 0.07) booking.Cancel(bookedAt);
                            else if (roll < 0.13) booking.MarkNoShow(now);
                            else booking.Complete(now);
                        }
                        else if (roll < 0.05) booking.Cancel(bookedAt);

                        if (start - now < TimeSpan.FromHours(24) && booking.IsActive) booking.MarkReminderQueued(now);
                        yield return booking;
                        t = RoundUp(t + service.Duration + service.Buffer, business.SlotStepMinutes);
                    }
                }
            }
        }
    }
}
