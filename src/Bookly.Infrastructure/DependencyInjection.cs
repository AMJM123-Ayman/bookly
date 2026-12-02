using Bookly.Infrastructure.Bookings;
using Bookly.Infrastructure.Data;
using Bookly.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bookly.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Database (SQLite by default, PostgreSQL when Database:Provider = "Postgres"), booking and email.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var provider = config["Database:Provider"] ?? "Sqlite";
        var cs = config.GetConnectionString("Default") ?? "Data Source=bookly.db";
        services.AddDbContextFactory<BooklyDb>(o =>
        {
            if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase)) o.UseNpgsql(cs);
            else o.UseSqlite(cs);
            // Booking → Service/Staff are both filtered by the same business, so the warning doesn't apply.
            o.ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));
        });
        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<BooklyDb>>().CreateDbContext());
        services.AddSingleton<TenantDb>();

        services.AddSingleton(TimeProvider.System);
        services.Configure<LinkOptions>(config.GetSection("Links"));
        services.AddSingleton<ManageTokens>();
        services.AddSingleton<BookingEvents>();
        services.AddSingleton<BookingService>();

        services.Configure<EmailOptions>(config.GetSection("Email"));
        if (config.GetValue("Email:Mode", EmailMode.Disabled) == EmailMode.Smtp) services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else services.AddSingleton<IEmailSender, PickupDirectoryEmailSender>();
        services.AddSingleton<EmailDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailDispatcher>());
        services.AddSingleton<ReminderJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ReminderJob>());
        return services;
    }
}
