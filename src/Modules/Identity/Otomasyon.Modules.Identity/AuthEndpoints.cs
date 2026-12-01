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
        IRequestChannel channel)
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

        // The password is right; the login permission decides whether this channel may open a session.
        if (!await permissions.HasAsync(user.Id, IdentityPermissions.Login, channel.Current))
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
            await permissions.EffectiveAsync(user.Id, channel.Current));
}
