using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Identity.Desktop;

namespace Otomasyon.Modules.Identity.Devices;

/// <summary>
/// The registered device the request comes from (ADR 0004). A browser says it with its device cookie; the desktop app with its session
/// and, while it signs in, with the device token in the body (ADR 0034, <see cref="PresentAtSignIn"/>). One never stands in for the other.
/// </summary>
internal sealed class RequestDevice(IHttpContextAccessor accessor, DeviceCookie cookie)
{
    private bool signingIn;
    private Guid? presented;

    /// <summary>Whether the request is the desktop app's; otherwise it is a browser's.</summary>
    public bool IsDesktopApp => accessor.HttpContext is { } http && DesktopRequest.Is(http);

    /// <summary>The device's id, or null when the request names none or not genuinely; whether it may be used is another question.</summary>
    public Guid? Id =>
        !IsDesktopApp ? cookie.DeviceId
        : signingIn ? presented
        : DesktopRequest.SessionOf(accessor.HttpContext?.User)?.DeviceId;

    /// <summary>
    /// The device the app names at its sign-in, or null when it names none. A session the request still carries does not count: whoever
    /// has only that must not get the device's token for it.
    /// </summary>
    public void PresentAtSignIn(Guid? deviceId)
    {
        signingIn = true;
        presented = deviceId;
    }

    /// <summary>
    /// Makes the device known for later: a browser gets its cookie; the app gets its token in the answer. The rest of this request
    /// already counts as coming from it.
    /// </summary>
    public void Assign(Guid deviceId)
    {
        if (IsDesktopApp)
        {
            PresentAtSignIn(deviceId);
        }
        else
        {
            cookie.Issue(deviceId);
        }
    }
}
