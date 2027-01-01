using System.Security.Claims;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Web.Http;

public static class CurrentUserExtensions
{
    /// <summary>The user as the screens ask for them: names, roles and the permissions on this channel.</summary>
    public static ClaimsPrincipal ToPrincipal(this CurrentUserResponse user)
    {
        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.UserName),
            new(UserClaims.FullName, user.FullName),
            .. user.Roles.Select(role => new Claim(ClaimTypes.Role, role)),
            .. user.Permissions.Select(permission => new Claim(UserClaims.Permission, permission)),
        ];

        // Any text makes the identity a signed-in one; nobody reads which.
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "api"));
    }
}
