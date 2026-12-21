using System.Security.Claims;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;

namespace QFlow.Web.Services;

public static class UserExtensions
{
    public static string GetUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("No signed-in user.");

    public static int? GetBranchId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue("BranchId"), out var id) ? id : null;

    public static ActingUser ToActor(this ClaimsPrincipal user) =>
        new(user.GetUserId(), user.GetBranchId(), user.IsInRole(Roles.Admin), user.IsInRole(Roles.Manager));
}
