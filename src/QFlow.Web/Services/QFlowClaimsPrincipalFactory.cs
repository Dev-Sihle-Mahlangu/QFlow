using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using QFlow.Core.Entities;

namespace QFlow.Web.Services;

/// <summary>Adds the user's branch and display name to the login cookie so authorisation checks need no extra query.</summary>
public class QFlowClaimsPrincipalFactory : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>
{
    public QFlowClaimsPrincipalFactory(UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager,
        IOptions<IdentityOptions> options) : base(userManager, roleManager, options)
    {
    }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim("FullName", user.FullName));
        if (user.BranchId.HasValue) identity.AddClaim(new Claim("BranchId", user.BranchId.Value.ToString()));
        return identity;
    }
}
