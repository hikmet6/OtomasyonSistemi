using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Otomasyon.Modules.Identity.Desktop;

/// <summary>On the endpoints where the desktop app signs in and out: a request there is the app's also without a session.</summary>
internal sealed class DesktopDoor;

/// <summary>
/// On the endpoint where the app signs out: it goes by the token alone, and nobody is let in first. Letting somebody in is given up when
/// the caller goes, and the sign-out of an app that is closing would be lost with it.
/// </summary>
internal sealed class DesktopSignOut;

/// <summary>
/// Which requests are the desktop app's: everyone with a bearer token, good or not, and those at the app's own door. Their cookies say
/// nothing, neither about the user nor about the device, so a session of the app and one of a browser never mix in a request.
/// </summary>
internal static class DesktopRequest
{
    private const string SessionClaim = "otomasyon:desktop-session";
    private const string DeviceClaim = "otomasyon:desktop-device";

    public static bool Is(HttpContext http) =>
        DesktopSessionToken.IsIn(http.Request) || http.GetEndpoint()?.Metadata.GetMetadata<DesktopDoor>() is not null;

    /// <summary>
    /// The session beside the user in the request's principal. An identity of its own, which a principal from a cookie never has; and in
    /// the principal because that is what SignalR hands on when a hub runs outside the request.
    /// </summary>
    public static ClaimsIdentity IdentityOf(Guid sessionId, Guid deviceId) =>
        new([new Claim(SessionClaim, sessionId.ToString("N")), new Claim(DeviceClaim, deviceId.ToString("N"))], DesktopSessionHandler.SchemeName);

    /// <summary>The session the request was let in with; null for a request of a browser or without a session that stands.</summary>
    public static (Guid SessionId, Guid DeviceId)? SessionOf(ClaimsPrincipal? user)
    {
        var own = user?.Identities.FirstOrDefault(i => i.AuthenticationType == DesktopSessionHandler.SchemeName);
        return Guid.TryParseExact(own?.FindFirst(SessionClaim)?.Value, "N", out var session)
            && Guid.TryParseExact(own?.FindFirst(DeviceClaim)?.Value, "N", out var device)
                ? (session, device)
                : null;
    }
}
