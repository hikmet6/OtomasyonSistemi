using System.Globalization;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Devices;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace Otomasyon.Modules.Identity;

internal static partial class AuthEndpoints
{
    /// <summary>The rate limit of the sign-in endpoint (see <see cref="IdentityModule"/>).</summary>
    public const string RateLimit = "sign-in";

    /// <summary>What the column takes; no user has a longer name.</summary>
    private const int UserNameLength = 256;

    /// <summary>Hashed like a user's password, so a name nobody has takes as long to refuse as a wrong password.</summary>
    private static readonly Lazy<string> NobodysHash = new(() => new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString()));

    public static void Map(IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth");
        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(RateLimit);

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
        StrangerAttempts strangers,
        ILoggerFactory logs,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (request.UserName is not { Length: > 0 and <= UserNameLength } || request.Password is null)
        {
            return InvalidCredentials();
        }

        var address = http.Connection.RemoteIpAddress;
        var log = logs.CreateLogger(typeof(AuthEndpoints));
        var user = await users.FindByNameAsync(request.UserName);
        if (user is { IsActive: false })
        {
            user = null;
        }

        // Wrong passwords lock the account only when they come from an approved device of the user; from anywhere else they are
        // counted apart (StrangerAttempts), so nobody outside can lock the user out of those devices.
        var result = user is not null && await channel.ForUserAsync(user.Id, cancellationToken) != Channels.None
            ? await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)
            : await CheckStrangerAsync(user, request, users, strangers, ClientNetwork.Of(address));
        if (result.IsLockedOut)
        {
            SignInRefused(log, "çok deneme, bir süre kapalı", Plain(request.UserName), address);
            return Results.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da yöneticinize başvurun.");
        }

        if (!result.Succeeded || user is null)
        {
            SignInRefused(log, "kullanıcı adı veya şifre hatalı", Plain(request.UserName), address);
            return InvalidCredentials();
        }

        // The device cookie is a bearer token someone could copy to a home browser, so a user flagged
        // "Yalnızca işyeri ağından" must also come from a location's network. Fails closed: an unknown
        // address, or no location with a range at all, refuses the sign-in. Checked before the device
        // step, so a refused attempt registers no device, issues no device cookie and approves nothing.
        if (user.WorkNetworkOnly
            && !await branches.IsInAnyAllowedNetworkAsync(http.Connection.RemoteIpAddress, cancellationToken))
        {
            SignInRefused(log, "şifre doğru, işyeri ağı dışından", Plain(request.UserName), address);
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Bu kullanıcı yalnızca işyeri ağından giriş yapabilir.");
        }

        // The password is right, so the device becomes known: a new one is registered as pending.
        var device = await devices.ForSignInAsync(user, http.Request.Headers.UserAgent.ToString(), cancellationToken);
        var current = await channel.ForUserAsync(user.Id, cancellationToken);
        if (current == Channels.None && device.Status != DeviceStatus.Approved)
        {
            SignInRefused(log, "şifre doğru, cihaz onaysız", Plain(request.UserName), address);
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

    /// <summary>
    /// The password from a browser that is no approved device of the user, or for a name nobody has (<paramref name="user"/> null):
    /// both are counted, looked at and answered alike, so the answer does not tell which names exist.
    /// </summary>
    private static async Task<SignInResult> CheckStrangerAsync(
        AppUser? user, LoginRequest request, UserManager<AppUser> users, StrangerAttempts strangers, string network)
    {
        var name = users.NormalizeName(request.UserName);
        if (strangers.Start(name, network) is not { } left)
        {
            return SignInResult.LockedOut;
        }

        if (user is null)
        {
            users.PasswordHasher.VerifyHashedPassword(new AppUser(), NobodysHash.Value, request.Password);
        }
        else if (await users.CheckPasswordAsync(user, request.Password))
        {
            strangers.Succeeded(name, network);
            return SignInResult.Success;
        }

        return left == 0 ? SignInResult.LockedOut : SignInResult.Failed;
    }

    /// <summary>A name as somebody typed it, for one line of the log: without what would start another line or hide a part of this one.</summary>
    private static string Plain(string text)
    {
        const int length = 64;
        var plain = new string([.. text.Take(length).Select(c => char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? '?' : c)]);
        return text.Length > length ? plain + "…" : plain;
    }

    // Turkish, as the owner looks for it in the service's log.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Başarısız giriş ({Reason}): kullanıcı {UserName}, adres {Address}")]
    private static partial void SignInRefused(ILogger logger, string reason, string userName, IPAddress? address);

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
