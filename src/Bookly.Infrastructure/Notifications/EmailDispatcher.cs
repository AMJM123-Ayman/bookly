using Bookly.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bookly.Infrastructure.Notifications;

/// <summary>Drains the outbox every few seconds, retrying failures with backoff.</summary>
public sealed partial class EmailDispatcher(
    IDbContextFactory<BooklyDb> dbs,
    IEmailSender sender,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    ILogger<EmailDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Mode == EmailMode.Disabled) return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), clock);
        try
        {
            do
            {
                try { await ProcessDueAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { LogLoopFailed(ex); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Sends every due email once and returns how many went out.</summary>
    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        await using var db = await dbs.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();

        var due = await db.OutboxEmails
            .Where(e => e.SentAt == null && e.NextAttemptAt <= now)
            .OrderBy(e => e.NextAttemptAt)
            .Take(20)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var email in due)
        {
            // Lease the email for two minutes. Only one app instance can move NextAttemptAt from the value it
            // read, so two dispatchers never send the same message.
            var leased = await db.OutboxEmails
                .Where(e => e.Id == email.Id && e.SentAt == null && e.NextAttemptAt == email.NextAttemptAt)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, now.AddMinutes(2)), ct);
            if (leased == 0) continue;

            try
            {
                await sender.SendAsync(email, ct);
                email.MarkSent(clock.GetUtcNow());
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                email.MarkFailed(ex.Message, clock.GetUtcNow(), options.Value.MaxAttempts);
                LogSendFailed(ex, email.Id, email.Attempts);
            }
            // Save after each one: a crash mid-batch must not resend what already went out.
            await db.SaveChangesAsync(ct);
        }
        return sent;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email dispatcher loop failed")]
    private partial void LogLoopFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending email {EmailId} failed (attempt {Attempt})")]
    private partial void LogSendFailed(Exception ex, Guid emailId, int attempt);
}
