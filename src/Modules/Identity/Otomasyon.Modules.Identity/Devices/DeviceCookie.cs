using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace Otomasyon.Modules.Identity.Devices;

/// <summary>
/// The device cookie: the registered device's id, protected (encrypted and signed) with ASP.NET Core
/// Data Protection, so a browser can neither read nor forge nor alter it. HttpOnly, Secure and
/// SameSite=Strict; anything that does not unprotect to a device id counts as no device.
/// </summary>
internal sealed class DeviceCookie(IHttpContextAccessor accessor, IDataProtectionProvider protection, TimeProvider clock)
{
    public const string Name = "otomasyon.cihaz";

    // Browsers cap a cookie's lifetime at about 400 days; every sign-in writes it again, so a device in
    // use never expires.
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    private readonly IDataProtector _protector = protection.CreateProtector("Otomasyon.Identity.DeviceCookie.v1");
    private bool _read;
    private Guid? _deviceId;

    /// <summary>The device this request comes from, or null when the cookie is missing or not genuine.</summary>
    public Guid? DeviceId
    {
        get
        {
            if (!_read)
            {
                _deviceId = Read();
                _read = true;
            }

            return _deviceId;
        }
    }

    /// <summary>Hands the device its cookie; the rest of this request already counts as coming from it.</summary>
    public void Issue(Guid deviceId)
    {
        var response = accessor.HttpContext?.Response
            ?? throw new InvalidOperationException("The device cookie can only be issued during a request.");

        response.Cookies.Append(Name, _protector.Protect(deviceId.ToString("N")), new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,
            Path = "/",
            Expires = clock.GetUtcNow().Add(Lifetime),
        });

        _deviceId = deviceId;
        _read = true;
    }

    private Guid? Read()
    {
        var value = accessor.HttpContext?.Request.Cookies[Name];
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            return Guid.TryParseExact(_protector.Unprotect(value), "N", out var id) ? id : null;
        }
        catch (CryptographicException)
        {
            // Tampered with, made by another key ring, or not ours at all.
            return null;
        }
    }
}
