using Microsoft.AspNetCore.DataProtection;
using Otomasyon.Modules.Identity.Devices;

namespace Otomasyon.Modules.Identity.Desktop;

/// <summary>
/// What the desktop app keeps to be known again, as a browser keeps its device cookie. It is only ever in the body of a sign-in and
/// in the answer to it. It opens nothing by itself: it goes with a password.
/// </summary>
internal sealed class DesktopDeviceToken(IDataProtectionProvider protection)
{
    /// <summary>Several times what one takes; anything longer is not looked at.</summary>
    private const int MaxLength = 1024;

    private readonly IDataProtector protector = protection.CreateProtector("Otomasyon.Identity.DesktopDevice.v1");

    public string For(Guid deviceId) => protector.ProtectDevice(deviceId);

    /// <summary>The device the token was made for, or null when there is none or it is not genuine.</summary>
    public Guid? Read(string? token) => token is { Length: > 0 and <= MaxLength } ? protector.UnprotectDevice(token) : null;
}
