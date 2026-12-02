using Bookly.Infrastructure.Data;
using Bookly.Web.Demo;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Bookly.Web.Account;

public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var account = app.MapGroup("/account").ExcludeFromDescription();

        // [FromForm] makes the endpoint check the antiforgery token.
        account.MapPost("/logout", async ([FromForm] string? returnUrl, SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return TypedResults.LocalRedirect(returnUrl is { Length: > 0 } && returnUrl.StartsWith('/') ? returnUrl : "/");
        });

        // One click into a filled-in dashboard, for people trying the project.
        account.MapGet("/demo", async (string? to, IOptions<DemoOptions> demo, UserManager<AppUser> users, SignInManager<AppUser> signIn) =>
        {
            if (!demo.Value.Enabled) return Results.NotFound();
            var user = await users.FindByEmailAsync(DemoData.OwnerEmail);
            if (user is null) return Results.NotFound();

            await signIn.SignInAsync(user, isPersistent: false);
            return Results.LocalRedirect(to is not null && to.StartsWith("/app", StringComparison.Ordinal) ? to : "/app");
        });
    }
}
