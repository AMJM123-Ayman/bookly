using System.Security.Claims;
using Bookly.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Bookly.Web.Account;

public static class BooklyClaims
{
    public const string Business = "bookly:business";
    public const string Name = "bookly:name";

    public static Guid BusinessId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(Business), out var id) ? id : Guid.Empty;

    public static string DisplayName(this ClaimsPrincipal user) =>
        user.FindFirstValue(Name) ?? user.Identity?.Name ?? "";
}

/// <summary>Puts the owner's business id in the cookie, so every request knows its tenant without a lookup.</summary>
public sealed class BusinessClaimsFactory(UserManager<AppUser> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(BooklyClaims.Business, user.BusinessId.ToString()));
        identity.AddClaim(new Claim(BooklyClaims.Name, user.DisplayName));
        return identity;
    }
}
