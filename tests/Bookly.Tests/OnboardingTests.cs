using Bookly.Web.Account;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bookly.Tests;

public class OnboardingTests(TestApp app) : IClassFixture<TestApp>
{
    private async Task<(Guid BusinessId, string Slug)> SignUpAsync(string businessName, string email)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var onboarding = scope.ServiceProvider.GetRequiredService<Onboarding>();
        var (user, errors) = await onboarding.CreateAsync(
            new SignUp("Ayman Ashraf", businessName, email, "a long enough password", "Africa/Cairo", "EGP"), default);

        Assert.Empty(errors);
        await using var db = await app.Dbs.OpenUnscopedAsync();
        var business = await db.Businesses.SingleAsync(b => b.Id == user!.BusinessId);
        return (business.Id, business.Slug);
    }

    [Fact]
    public async Task New_business_can_take_bookings_straight_away()
    {
        var (id, slug) = await SignUpAsync("Smile Corner", "owner1@example.com");

        await using var db = await app.Dbs.OpenAsync(id);
        var business = await db.Businesses.SingleAsync(b => b.Id == id);
        var service = await db.Services.SingleAsync();

        Assert.Equal("smile-corner", slug);
        var slots = await app.Bookings.FreeSlotsAsync(db, business, service.Id, null, new DateOnly(2026, 12, 7), default);
        Assert.NotEmpty(slots);
    }

    [Fact]
    public async Task Same_business_name_gets_its_own_link()
    {
        var first = await SignUpAsync("Glow Studio", "owner2@example.com");
        var second = await SignUpAsync("Glow Studio", "owner3@example.com");

        Assert.Equal("glow-studio", first.Slug);
        Assert.Equal("glow-studio-2", second.Slug);
    }

    [Fact]
    public async Task Email_can_only_be_used_once()
    {
        await SignUpAsync("First Place", "taken@example.com");

        await using var scope = app.Services.CreateAsyncScope();
        var (user, errors) = await scope.ServiceProvider.GetRequiredService<Onboarding>().CreateAsync(
            new SignUp("Someone", "Second Place", "taken@example.com", "a long enough password", "Africa/Cairo", "EGP"), default);

        Assert.Null(user);
        Assert.Single(errors);
    }
}
