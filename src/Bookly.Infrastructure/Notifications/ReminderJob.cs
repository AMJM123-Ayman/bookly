using Bookly.Domain;
using Bookly.Infrastructure.Bookings;
using Bookly.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bookly.Infrastructure.Notifications;

/// <summary>Queues a reminder email about 24 hours before each appointment, once per booking.</summary>
public sealed partial class ReminderJob(
    IDbContextFactory<BooklyDb> dbs,
    BookingService bookings,
    TimeProvider clock,
    ILogger<ReminderJob> log) : BackgroundService
{
    public static readonly TimeSpan LeadTime = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        try
        {
            do
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { LogFailed(ex); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await using var db = await dbs.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var until = now + LeadTime;

        var due = await db.Bookings.IgnoreQueryFilters()
            .Include(b => b.StaffMember)
            .Where(b => b.Status == BookingStatus.Confirmed && b.ReminderQueuedAt == null && b.StartUtc > now && b.StartUtc <= until)
            .OrderBy(b => b.StartUtc)
            .Take(200)
            .ToListAsync(ct);
        if (due.Count == 0) return 0;

        var businessIds = due.Select(b => b.BusinessId).Distinct().ToList();
        var businesses = await db.Businesses.Where(b => businessIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);

        var queued = 0;
        foreach (var booking in due)
        {
            // Booked within the last day: the confirmation was the reminder.
            if (booking.StartUtc - booking.CreatedAt > LeadTime)
            {
                db.OutboxEmails.Add(BookingEmails.Remind(businesses[booking.BusinessId], booking,
                    booking.StaffMember!.Name, bookings.ManageUrl(booking.Id), now));
                queued++;
            }
            booking.MarkReminderQueued(now);
        }
        await db.SaveChangesAsync(ct);
        return queued;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reminder job failed")]
    private partial void LogFailed(Exception ex);
}
