using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Desktop;
using Otomasyon.Modules.Identity.Devices;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// A sign-in, the same for every door: who may come in, in which order that is asked, what the log says and what a refusal says.
/// A door adds only what its session is; which device the request comes from, <see cref="RequestDevice"/> says for both.
/// </summary>
internal sealed partial class SignInFlow(
    UserManager<AppUser> users,
    PermissionEvaluator permissions,
    IRequestChannel channel,
    RequestDevice requestDevice,
    DeviceRegistry devices,
    DesktopDeviceToken deviceTokens,
    IBranchDirectory branches,
    DeviceAttempts attempts,
    StrangerAttempts strangers,
    ILoggerFactory logs)
{
    /// <summary>What the column takes; no user has a longer name.</summary>
    private const int UserNameLength = 256;

    /// <summary>Hashed like a user's password, so a name nobody has takes as long to refuse as a wrong password.</summary>
    private static readonly Lazy<string> NobodysHash = new(() => new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString()));

    /// <summary>The owner looks for these lines under this name in the service's log.</summary>
    private readonly ILogger log = logs.CreateLogger(typeof(AuthEndpoints));

    /// <param name="open">
    /// Opens the session of a user who may come in on the device, and answers with it; null when the device was revoked at that moment.
    /// </param>
    public async Task<IResult> RunAsync(
        HttpContext http, string? userName, string? password, Func<AppUser, Guid, Task<IResult?>> open, CancellationToken cancellationToken)
    {
        // Phones put a blank at the end.
        userName = userName?.Trim();
        if (userName is not { Length: > 0 and <= UserNameLength } || password is null)
        {
            return InvalidCredentials();
        }

        var address = http.Connection.RemoteIpAddress;
        var user = await users.FindByNameAsync(userName);

        // The approved device of the user this comes from. Asked for a passive user too: whoever has left may have kept its key, and the log names it.
        var deviceId = user is not null && await channel.ForUserAsync(user.Id, cancellationToken) != Channels.None ? requestDevice.Id : null;

        // The database also finds a user by a text that is not the name (full-width letters, signs nobody sees). Whoever types one is
        // nobody, or every such text would bring new guesses: the strangers are counted by the name as it was typed.
        if (user is { IsActive: false } || (user is not null && StrangerAttempts.KeyOf(userName) != StrangerAttempts.KeyOf(user.UserName!)))
        {
            user = null;
        }

        // A wrong password from an approved device of the user counts for the user on that device alone (DeviceAttempts). From anywhere else,
        // and for nobody, it is counted apart (StrangerAttempts), so nobody outside can have the user refused on those devices.
        var result = user is not null && deviceId is { } approved
            ? await CheckOnDeviceAsync(user, approved, password, cancellationToken)
            : await CheckStrangerAsync(user, userName, password, ClientNetwork.Of(address));
        if (result.IsLockedOut)
        {
            await LogRefusedAsync("çok deneme, bir süre kapalı");
            return Results.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da yöneticinize başvurun.");
        }

        if (!result.Succeeded || user is null)
        {
            await LogRefusedAsync("kullanıcı adı veya şifre hatalı");
            return InvalidCredentials();
        }

        // The device cookie (or the app's device token) is a bearer token someone could copy to a home browser, so a user flagged
        // "Yalnızca işyeri ağından" must also come from a location's network. Fails closed: an unknown
        // address, or no location with a range at all, refuses the sign-in. Checked before the device
        // step, so a refused attempt registers no device, issues no device cookie and approves nothing.
        // From the count to the line in the log nothing stops when the caller hangs up, or whoever has the password could stay out of it.
        if (user.WorkNetworkOnly
            && !await branches.IsInAnyAllowedNetworkAsync(http.Connection.RemoteIpAddress, CancellationToken.None))
        {
            await LogRefusedAsync("şifre doğru, işyeri ağı dışından");
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Bu kullanıcı yalnızca işyeri ağından giriş yapabilir.");
        }

        // The password is right, so the device becomes known: a new one is registered as pending.
        var device = await devices.ForSignInAsync(user, http.Request.Headers.UserAgent.ToString(), CancellationToken.None);
        var current = await channel.ForUserAsync(user.Id, CancellationToken.None);
        if (current == Channels.None && device.Status != DeviceStatus.Approved)
        {
            return await NotApprovedAsync(device.Id, device.Status);
        }

        // The login permission decides whether this channel may open a session.
        if (!await permissions.HasAsync(user.Id, IdentityPermissions.Login, current, cancellationToken))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Bu cihazdan giriş yetkiniz yok. Yöneticinize başvurun.");
        }

        return await open(user, device.Id) ?? await NotApprovedAsync(device.Id, DeviceStatus.Revoked);

        async Task<IResult> NotApprovedAsync(Guid registered, DeviceStatus status)
        {
            await LogRefusedAsync("şifre doğru, cihaz onaysız");
            var extensions = new Dictionary<string, object?> { [LoginProblem.DeviceStatus] = status.ToString() };
            if (requestDevice.IsDesktopApp)
            {
                // A browser has its cookie by now; the app is known again only by what stands in the answer.
                extensions[LoginProblem.DeviceToken] = deviceTokens.For(registered);
            }

            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: status == DeviceStatus.Revoked
                    ? "Bu cihazın kaydı iptal edildi. Yöneticinize başvurun."
                    : "Bu cihaz yönetici onayı bekliyor. Onaylandıktan sonra tekrar giriş yapın.",
                extensions: extensions);
        }

        // The key of an approved device can be copied, so the line says which device the administrator has to revoke. Names repeat; the
        // number is the one that "otomasyon-admin status" prints.
        async Task LogRefusedAsync(string reason)
        {
            if (deviceId is { } id && await devices.NameOfAsync(id) is { } device)
            {
                SignInRefusedOnDevice(log, reason, PlainTyped(userName), address, Plain(device), id);
            }
            else
            {
                SignInRefused(log, reason, PlainTyped(userName), address);
            }
        }
    }

    /// <summary>The password from an approved device of the user. The attempt is counted and written first, and nothing is held while the hash is made.</summary>
    private async Task<SignInResult> CheckOnDeviceAsync(AppUser user, Guid deviceId, string password, CancellationToken cancellationToken)
    {
        if (await attempts.StartAsync(user.Id, deviceId, cancellationToken) is not { } left)
        {
            return SignInResult.LockedOut;
        }

        if (await users.CheckPasswordAsync(user, password))
        {
            await attempts.SucceededAsync(user.Id, deviceId);
            return SignInResult.Success;
        }

        return left == 0 ? SignInResult.LockedOut : SignInResult.Failed;
    }

    /// <summary>
    /// The password from a device that is no approved one of the user, or for a name nobody has (<paramref name="user"/> null):
    /// both are counted, looked at and answered alike, so the answer does not tell which names exist.
    /// </summary>
    private async Task<SignInResult> CheckStrangerAsync(AppUser? user, string userName, string password, string network)
    {
        if (strangers.Start(userName, network) is not { } left)
        {
            return SignInResult.LockedOut;
        }

        if (user is null)
        {
            users.PasswordHasher.VerifyHashedPassword(new AppUser(), NobodysHash.Value, password);
        }
        else if (await users.CheckPasswordAsync(user, password))
        {
            strangers.Succeeded(userName, network);
            return SignInResult.Success;
        }

        return left == 0 ? SignInResult.LockedOut : SignInResult.Failed;
    }

    /// <summary>
    /// The user name as somebody typed it. Commas and brackets set the fields of the line apart and no real name has them, so without them
    /// nobody outside writes an address or a device of their own into the line.
    /// </summary>
    private static string PlainTyped(string userName) => Plain(string.Concat(userName.Select(c => c is ',' or '(' or ')' ? '?' : c)));

    /// <summary>A user's or a device's name as somebody typed it, for one line of the log: without what would start another line or hide a part of this one.</summary>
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Başarısız giriş ({Reason}): kullanıcı {UserName}, adres {Address}, cihaz {Device} ({DeviceId})")]
    private static partial void SignInRefusedOnDevice(ILogger logger, string reason, string userName, IPAddress? address, string device, Guid deviceId);

    private static IResult InvalidCredentials() =>
        Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Kullanıcı adı veya şifre hatalı.");
}
