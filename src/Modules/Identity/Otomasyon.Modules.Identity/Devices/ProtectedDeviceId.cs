using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Otomasyon.Modules.Identity.Devices;

/// <summary>
/// A device's id encrypted and signed with Data Protection, as its holder keeps it. The purpose of the protector says what it is for,
/// so what was made for one is nothing to another.
/// </summary>
internal static class ProtectedDeviceId
{
    public static string ProtectDevice(this IDataProtector protector, Guid deviceId) => protector.Protect(deviceId.ToString("N"));

    public static Guid? UnprotectDevice(this IDataProtector protector, string value)
    {
        try
        {
            return Guid.TryParseExact(protector.Unprotect(value), "N", out var id) ? id : null;
        }
        catch (CryptographicException)
        {
            // Tampered with, made by another key ring or for another purpose, or not ours at all.
            return null;
        }
    }
}
