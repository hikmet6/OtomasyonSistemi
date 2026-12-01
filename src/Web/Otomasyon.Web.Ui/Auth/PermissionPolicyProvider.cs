using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Web.Ui.Auth;

/// <summary>
/// Turns the policy name <see cref="PermissionPolicy.For"/> builds into a check for the user's
/// <c>permission</c> claim, so pages can say <c>[Authorize(Policy = PermissionPolicy.For(key))]</c>.
/// This only hides screens; the API checks every request itself.
/// </summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(PermissionPolicy.Prefix, StringComparison.Ordinal))
        {
            var key = policyName[PermissionPolicy.Prefix.Length..];
            return Task.FromResult<AuthorizationPolicy?>(
                new AuthorizationPolicyBuilder().RequireClaim(UserClaims.Permission, key).Build());
        }

        return base.GetPolicyAsync(policyName);
    }
}

public static class UserPermissionExtensions
{
    /// <summary>Whether the signed-in user holds the permission on this device's channel.</summary>
    public static bool HasPermission(this ClaimsPrincipal user, string permissionKey) =>
        user.HasClaim(UserClaims.Permission, permissionKey);
}
