using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Devices;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Identity;

internal static class AuthEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth");
        auth.MapPost("/login", LoginAsync).AllowAnonymous();

        // Signing out is always allowed, even for a user who has lost the login permission.
        auth.MapPost("/logout", LogoutAsync).AllowAnonymous();
        auth.MapGet("/me", MeAsync);
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        PermissionEvaluator permissions,
        IRequestChannel channel,
        DeviceRegistry devices,
        IBranchDirectory branches,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var user = await users.FindByNameAsync(request.UserName);
        if (user is null || !user.IsActive)
        {
            return InvalidCredentials();
        }

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "Hesap kilitlendi. Bir süre sonra tekrar deneyin ya da yöneticinize başvurun.");
        }

        if (!result.Succeeded)
        {
            return InvalidCredentials();
        }

        // The device cookie is a bearer token someone could copy to a home browser, so a user flagged
        // "Yalnızca işyeri ağından" must also come from a location's network. Fails closed: an unknown
        // address, or no location with a range at all, refuses the sign-in. Checked before the device
        // step, so a refused attempt registers no device, issues no device cookie and approves nothing.
        if (user.WorkNetworkOnly
            && !await branches.IsInAnyAllowedNetworkAsync(http.Connection.RemoteIpAddress, cancellationToken))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Bu kullanıcı yalnızca işyeri ağından giriş yapabilir.");
        }

        // The password is right, so the device becomes known: a new one is registered as pending.
        var device = await devices.ForSignInAsync(user, http.Request.Headers.UserAgent.ToString(), cancellationToken);
        var current = await channel.ForUserAsync(user.Id, cancellationToken);
        if (current == Channels.None && device.Status != DeviceStatus.Approved)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: device.Status == DeviceStatus.Revoked
                    ? "Bu cihazın kaydı iptal edildi. Yöneticinize başvurun."
                    : "Bu cihaz yönetici onayı bekliyor. Onaylandıktan sonra tekrar giriş yapın.",
                extensions: new Dictionary<string, object?> { [LoginProblem.DeviceStatus] = device.Status.ToString() });
        }

        // The login permission decides whether this channel may open a session.
        if (!await permissions.HasAsync(user.Id, IdentityPermissions.Login, current, cancellationToken))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Bu cihazdan giriş yetkiniz yok. Yöneticinize başvurun.");
        }

        await signIn.SignInAsync(user, isPersistent: false);
        return Results.Ok(await ToResponseAsync(user, users, permissions, channel));
    }

    private static async Task<IResult> LogoutAsync(SignInManager<AppUser> signIn)
    {
        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal principal, UserManager<AppUser> users, PermissionEvaluator permissions, IRequestChannel channel)
    {
        var user = await users.GetUserAsync(principal);
        return user is null
            ? Results.Unauthorized()
            : Results.Ok(await ToResponseAsync(user, users, permissions, channel));
    }

    private static IResult InvalidCredentials() =>
        Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Kullanıcı adı veya şifre hatalı.");

    private static async Task<CurrentUserResponse> ToResponseAsync(
        AppUser user, UserManager<AppUser> users, PermissionEvaluator permissions, IRequestChannel channel) =>
        new(
            user.Id,
            user.UserName!,
            user.FullName,
            [.. await users.GetRolesAsync(user)],
            await permissions.EffectiveAsync(user.Id, await channel.ForUserAsync(user.Id)));
}
