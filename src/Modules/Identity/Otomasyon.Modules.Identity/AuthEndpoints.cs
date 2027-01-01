using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Desktop;
using Otomasyon.Modules.Identity.Devices;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

internal static class AuthEndpoints
{
    /// <summary>The rate limit of the sign-in endpoints, one for both doors (see <see cref="IdentityModule"/>).</summary>
    public const string RateLimit = "sign-in";

    public static void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth");
        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(RateLimit);

        // Signing out is always allowed, even for a user who has lost the login permission.
        auth.MapPost("/logout", LogoutAsync).AllowAnonymous();
        auth.MapGet("/me", MeAsync);

        // The desktop app's own door (ADR 0004): the same rules, and a token in the answer in place of the cookies.
        var desktop = auth.MapGroup("/desktop").WithMetadata(new DesktopDoor());
        desktop.MapPost("/login", DesktopLoginAsync).AllowAnonymous().RequireRateLimiting(RateLimit);
        desktop.MapPost("/logout", DesktopLogoutAsync).AllowAnonymous().WithMetadata(new DesktopSignOut());
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        SignInFlow flow,
        SignInManager<AppUser> signIn,
        UserManager<AppUser> users,
        PermissionEvaluator permissions,
        IRequestChannel channel,
        HttpContext http,
        CancellationToken cancellationToken) =>
        DesktopRequest.Is(http)
            ? NotHere()
            : await flow.RunAsync(
                http,
                request.UserName,
                request.Password,
                async (user, _) =>
                {
                    await signIn.SignInAsync(user, isPersistent: false);
                    return Results.Ok(await ToResponseAsync(user, users, permissions, channel));
                },
                cancellationToken);

    private static async Task<IResult> LogoutAsync(SignInManager<AppUser> signIn, HttpContext http)
    {
        if (DesktopRequest.Is(http))
        {
            return NotHere();
        }

        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> DesktopLoginAsync(
        DesktopLoginRequest request,
        SignInFlow flow,
        RequestDevice device,
        DesktopDeviceToken deviceTokens,
        DesktopSessions sessions,
        UserManager<AppUser> users,
        PermissionEvaluator permissions,
        IRequestChannel channel,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        // The answer holds the secrets the app is known by, a refusal too.
        http.Response.Headers.CacheControl = "no-store";
        device.PresentAtSignIn(deviceTokens.Read(request.DeviceToken));
        return await flow.RunAsync(
            http,
            request.UserName,
            request.Password,
            async (user, deviceId) => await sessions.OpenAsync(user, deviceId, cancellationToken) is { } token
                ? Results.Ok(new DesktopLoginResponse(token, deviceTokens.For(deviceId), await ToResponseAsync(user, users, permissions, channel)))
                : null,
            cancellationToken);
    }

    /// <summary>By the token alone, so a session whose user may no longer do anything can be closed too.</summary>
    private static async Task<IResult> DesktopLogoutAsync(HttpRequest request, DesktopSessions sessions)
    {
        if (DesktopSessionToken.HashOf(request) is { } hash)
        {
            await sessions.CloseAsync(hash);
        }

        return Results.NoContent();
    }

    /// <summary>The browser's door answers with cookies, and the desktop app gets none.</summary>
    private static IResult NotHere() =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bu adres tarayıcı içindir; masaüstü uygulaması kendi adresinden giriş ve çıkış yapar.");

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal principal, UserManager<AppUser> users, PermissionEvaluator permissions, IRequestChannel channel)
    {
        var user = await users.GetUserAsync(principal);
        return user is null
            ? Results.Unauthorized()
            : Results.Ok(await ToResponseAsync(user, users, permissions, channel));
    }

    private static async Task<CurrentUserResponse> ToResponseAsync(
        AppUser user, UserManager<AppUser> users, PermissionEvaluator permissions, IRequestChannel channel) =>
        new(
            user.Id,
            user.UserName!,
            user.FullName,
            [.. await users.GetRolesAsync(user)],
            await permissions.EffectiveAsync(user.Id, await channel.ForUserAsync(user.Id)));
}
