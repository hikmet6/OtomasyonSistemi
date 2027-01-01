using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

internal static class AuthEndpoints
{
    /// <summary>The rate limit of the sign-in endpoint (see <see cref="IdentityModule"/>).</summary>
    public const string RateLimit = "sign-in";

    public static void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth");
        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(RateLimit);

        // Signing out is always allowed, even for a user who has lost the login permission.
        auth.MapPost("/logout", LogoutAsync).AllowAnonymous();
        auth.MapGet("/me", MeAsync);
    }

    private static Task<IResult> LoginAsync(
        LoginRequest request,
        SignInFlow flow,
        SignInManager<AppUser> signIn,
        UserManager<AppUser> users,
        PermissionEvaluator permissions,
        IRequestChannel channel,
        HttpContext http,
        CancellationToken cancellationToken) =>
        flow.RunAsync(
            http,
            request.UserName,
            request.Password,
            async user =>
            {
                await signIn.SignInAsync(user, isPersistent: false);
                return Results.Ok(await ToResponseAsync(user, users, permissions, channel));
            },
            cancellationToken);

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

    private static async Task<CurrentUserResponse> ToResponseAsync(
        AppUser user, UserManager<AppUser> users, PermissionEvaluator permissions, IRequestChannel channel) =>
        new(
            user.Id,
            user.UserName!,
            user.FullName,
            [.. await users.GetRolesAsync(user)],
            await permissions.EffectiveAsync(user.Id, await channel.ForUserAsync(user.Id)));
}
