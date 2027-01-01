using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Sessions;

namespace Otomasyon.Desktop.Device;

/// <summary>
/// The token the server knows this computer by (ADR 0034), sealed by Windows for the user who is signed in there: a copy of the file is worth nothing to another
/// user or on another computer. Writing and forgetting throw when they fail, as whoever calls has to say so to the person.
/// </summary>
public sealed class DeviceTokenFile(string path, ILogger<DeviceTokenFile> logger) : IDeviceTokenStore
{
    /// <summary>Our own part of the key: any program of the same user may ask Windows to open a file it sealed for that user.</summary>
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Otomasyon.Desktop.DeviceToken.v1");

    private readonly string next = path + ".yeni";

    /// <summary>Null when there is none, and also when it cannot be opened: then the computer registers itself anew at the next sign-in.</summary>
    public string? Read()
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The token of this computer cannot be opened and counts as none");
            return null;
        }
    }

    /// <summary>The old one stays until the new one is whole.</summary>
    public void Write(string token)
    {
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser));
            file.Flush(flushToDisk: true); // The name may be on the disk before the content is: a power cut in between would leave an empty file.
        }

        File.Move(next, path, overwrite: true);
    }

    public void Forget()
    {
        File.Delete(path);
        File.Delete(next); // Of a write that was cut short: it may hold a whole token too.
    }
}
