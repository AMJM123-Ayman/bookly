using System.Globalization;
using System.Threading.RateLimiting;
using Bookly.Infrastructure;
using Bookly.Infrastructure.Bookings;
using Bookly.Infrastructure.Data;
using Bookly.Web.Account;
using Bookly.Web.Api;
using Bookly.Web.Components;
using Bookly.Web.Demo;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

// Numbers end up in inline CSS (calendar positions), so never format them with a decimal comma.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

// A public demo box has no secret store. Its data is rebuilt on every start anyway, so a per-process key is
// fine there; anywhere else a missing secret still stops the app at start-up.
if (string.IsNullOrEmpty(builder.Configuration["Links:Secret"]) && builder.Configuration.GetValue<bool>("Demo:Enabled"))
    builder.Configuration["Links:Secret"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

// Under IIS the working directory isn't the app's folder, so pin a relative SQLite path to the content root.
var connection = builder.Configuration.GetConnectionString("Default") ?? "Data Source=bookly.db";
if (connection.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase) && connection["Data Source=".Length..] is var file && !Path.IsPathRooted(file))
    builder.Configuration["ConnectionStrings:Default"] = $"Data Source={Path.Combine(builder.Environment.ContentRootPath, file)}";

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection("Demo"));
builder.Services.AddScoped<Onboarding>();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();

// ---- Identity: cookie sign-in for business owners ----
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddAuthorization();
builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 10;
        // Length over composition rules (NIST SP 800-63B).
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
    })
    .AddEntityFrameworkStores<BooklyDb>()
    .AddSignInManager()
    .AddClaimsPrincipalFactory<BusinessClaimsFactory>()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "bookly.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.LoginPath = "/login";
    o.SlidingExpiration = true;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
});

// ---- Public API ----
builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<BooklyDb>("database");
var bookingsPerMinute = builder.Configuration.GetValue("RateLimiting:BookingsPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(PublicApi.BookingPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = bookingsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// Fail on start-up, not on the first booking, if the link secret is missing.
app.Services.GetRequiredService<ManageTokens>();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BooklyDb>();
    // SQLite ships with migrations; on PostgreSQL the schema is created directly.
    if (db.Database.IsSqlite()) await db.Database.MigrateAsync();
    else await db.Database.EnsureCreatedAsync();
    await DemoData.SeedAsync(scope.ServiceProvider);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    app.UseHsts();
}
// Friendly 404 page for the website; the API keeps its plain status codes.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"),
    site => site.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapOpenApi();
app.MapHealthChecks("/health");
app.MapPublicApi();
app.MapAccountEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();

public partial class Program;
