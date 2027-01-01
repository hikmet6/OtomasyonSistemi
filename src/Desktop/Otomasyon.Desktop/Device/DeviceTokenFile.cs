using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Sessions;

namespace Otomasyon.Desktop.Device;

/// <summary>
/// The tokens the servers know this computer by (ADR 0034), each with the address of its server, sealed together by Windows for the user who is signed in there:
/// a copy of the file is worth nothing to another user or on another computer. Writing and forgetting throw when they fail, as whoever calls has to say so to the person.
/// </summary>
public sealed class DeviceTokenFile(string path, ILogger<DeviceTokenFile> logger) : IDeviceTokenStore
{
    /// <summary>Our own part of the key: any program of the same user may ask Windows to open a file it sealed for that user.</summary>
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Otomasyon.Desktop.DeviceToken.v1");

    /// <summary>With a program that has the file open, a virus scanner or a backup. So neither reading nor writing is for the thread of the window.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private readonly string next = path + ".yeni";

    // Of two writes at once, the second has to know what the first wrote.
    private readonly Lock writing = new();

    /// <summary>
    /// Null when there is none, and also when it cannot be opened: then the computer registers itself anew at the next sign-in. Throws when another program keeps it
    /// to itself: that one is still good, and the next sign-in may not put another in its place.
    /// </summary>
    public string? Read(Uri server) => ReadAll().GetValueOrDefault(Of(server));

    /// <summary>The old one stays until the new one is whole, and those of other servers stay with it.</summary>
    public void Write(Uri server, string token)
    {
        lock (writing)
        {
            var tokens = ReadAll();
            tokens[Of(server)] = token;
            var content = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(tokens), Entropy, DataProtectionScope.CurrentUser);
            Patiently(() =>
            {
                using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    file.Write(content);
                    file.Flush(flushToDisk: true); // The name may be on the disk before the content is: a power cut in between would leave an empty file.
                }

                File.Move(next, path, overwrite: true);
            });
        }
    }

    public void Forget()
    {
        File.Delete(path);
        File.Delete(next); // Of a write that was cut short: it may hold a whole token too.
    }

    private static string Of(Uri server) => server.GetLeftPart(UriPartial.Authority);

    private Dictionary<string, string> ReadAll()
    {
        try
        {
            byte[] content = [];
            Patiently(() => content = File.ReadAllBytes(path));
            return JsonSerializer.Deserialize<Dictionary<string, string>>(ProtectedData.Unprotect(content, Entropy, DataProtectionScope.CurrentUser)) ?? [];
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or IOException or UnauthorizedAccessException && !IsHeld(exception))
        {
            logger.LogWarning(exception, "The token of this computer cannot be opened and counts as none");
            return [];
        }
    }

    private static void Patiently(Action step)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                step();
                return;
            }
            catch (Exception exception) when (clock.Elapsed < Patience
                && exception is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.</summary>
    private static bool IsHeld(Exception exception) => (exception.HResult & 0xFFFF) is 32 or 33;
}
