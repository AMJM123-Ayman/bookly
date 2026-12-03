using Bookly.Domain;
using Bookly.Infrastructure.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Bookly.Infrastructure.Data;

public sealed class AppUser : IdentityUser
{
    public Guid BusinessId { get; set; }
    public string DisplayName { get; set; } = "";
}

public sealed class BooklyDb(DbContextOptions<BooklyDb> options) : IdentityDbContext<AppUser>(options)
{
    /// <summary>
    /// The business this context works for. Services, staff, hours, time off and bookings of every other
    /// business are filtered out of every query. Left empty, those tables look empty.
    /// </summary>
    public Guid TenantId { get; set; }

    public DbSet<Business> Businesses => Set<Business>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<StaffMember> Staff => Set<StaffMember>();
    public DbSet<WorkingHours> WorkingHours => Set<WorkingHours>();
    public DbSet<TimeOff> TimeOff => Set<TimeOff>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<OutboxEmail> OutboxEmails => Set<OutboxEmail>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        var b = builder;

        b.Entity<AppUser>(u =>
        {
            u.Property(x => x.DisplayName).HasMaxLength(80);
            u.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Business>(e =>
        {
            e.ToTable("Businesses");
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Slug).HasMaxLength(40);
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.AccentColor).HasMaxLength(7);
            e.Property(x => x.Tagline).HasMaxLength(140);
            e.Property(x => x.Address).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.CoverUrl).HasMaxLength(500);
            e.Ignore(x => x.Zone);
            e.HasIndex(x => x.Slug).IsUnique();
        });

        b.Entity<Service>(e =>
        {
            e.ToTable("Services");
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Price).HasPrecision(10, 2);
            e.Ignore(x => x.Duration);
            e.Ignore(x => x.Buffer);
            e.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => x.BusinessId == TenantId);
        });

        b.Entity<StaffMember>(e =>
        {
            e.ToTable("Staff");
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Title).HasMaxLength(80);
            e.Property(x => x.ScheduleVersion).IsConcurrencyToken();
            e.Property(x => x.Color).HasMaxLength(7);
            e.Property(x => x.PhotoUrl).HasMaxLength(500);
            e.Ignore(x => x.Initials);
            e.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Services).WithMany(x => x.Staff).UsingEntity("StaffServices");
            e.HasMany(x => x.Hours).WithOne().HasForeignKey(x => x.StaffMemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => x.BusinessId == TenantId);
        });

        b.Entity<WorkingHours>(e =>
        {
            e.ToTable("WorkingHours");
            e.HasIndex(x => new { x.StaffMemberId, x.Day });
            e.HasQueryFilter(x => x.BusinessId == TenantId);
        });

        b.Entity<TimeOff>(e =>
        {
            e.ToTable("TimeOff");
            e.Property(x => x.Reason).HasMaxLength(120);
            e.HasIndex(x => new { x.StaffMemberId, x.StartUtc });
            e.HasOne<StaffMember>().WithMany().HasForeignKey(x => x.StaffMemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => x.BusinessId == TenantId);
        });

        b.Entity<Booking>(e =>
        {
            e.ToTable("Bookings");
            e.Property(x => x.ServiceName).HasMaxLength(80);
            e.Property(x => x.Price).HasPrecision(10, 2);
            e.Property(x => x.CustomerName).HasMaxLength(80);
            e.Property(x => x.CustomerEmail).HasMaxLength(256);
            e.Property(x => x.CustomerPhone).HasMaxLength(40);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Ignore(x => x.IsActive);
            e.Ignore(x => x.Duration);
            e.HasIndex(x => new { x.StaffMemberId, x.StartUtc });
            e.HasIndex(x => new { x.BusinessId, x.StartUtc });
            e.HasIndex(x => new { x.Status, x.StartUtc }); // the reminder job's "what's coming up?" query
            e.Property(x => x.IdempotencyKey).HasMaxLength(64);
            e.HasIndex(x => new { x.BusinessId, x.IdempotencyKey }).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
            e.HasOne<Business>().WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.StaffMember).WithMany().HasForeignKey(x => x.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => x.BusinessId == TenantId);
        });

        b.Entity<OutboxEmail>(e =>
        {
            e.ToTable("OutboxEmails");
            e.Property(x => x.Kind).HasMaxLength(40);
            e.Property(x => x.To).HasMaxLength(256);
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.HasIndex(x => new { x.SentAt, x.NextAttemptAt });
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite can't order or compare DateTimeOffset. Storing UTC ticks lets the same LINQ run on SQLite
        // and PostgreSQL. (This also covers the nullable columns.)
        if (Database.IsSqlite())
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcTicksConverter>();
    }

    private sealed class UtcTicksConverter() : ValueConverter<DateTimeOffset, long>(
        v => v.UtcTicks,
        v => new DateTimeOffset(v, TimeSpan.Zero));
}

/// <summary>Opens a context already pinned to one business.</summary>
public sealed class TenantDb(IDbContextFactory<BooklyDb> factory)
{
    public async Task<BooklyDb> OpenAsync(Guid businessId, CancellationToken ct = default)
    {
        var db = await factory.CreateDbContextAsync(ct);
        db.TenantId = businessId;
        return db;
    }

    /// <summary>For cross-business work only: background jobs and lookups by secret token.</summary>
    public Task<BooklyDb> OpenUnscopedAsync(CancellationToken ct = default) => factory.CreateDbContextAsync(ct);
}
