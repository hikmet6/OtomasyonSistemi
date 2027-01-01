using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Otomasyon.Desktop.Update;

/// <summary>
/// Where updates come from: the folder <c>/masaustu/</c> of the program's own server (ADR 0035). The feed there is read only after our key has
/// confirmed its signature. It names the SHA-256 of every package, which Velopack compares after the download; so the signature covers them too.
/// </summary>
internal sealed partial class SignedUpdateSource : IUpdateSource, IDisposable
{
    private const string Feed = "releases.win.json";

    private readonly Uri _folder;
    private readonly FeedKey _key;
    private readonly TimeSpan _patience;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _end = new();

    /// <param name="server">The address of the server, as the person entered it or the package brought it.</param>
    /// <param name="key">The key that has to have signed the feed.</param>
    /// <param name="patience">How long the server may stay silent: before an answer, and for each half megabyte of a package.</param>
    public SignedUpdateSource(Uri server, FeedKey key, TimeSpan patience)
    {
        _folder = new Uri(server, "/masaustu/");
        _key = key;
        _patience = patience;
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = patience,
            // The feed is about 400 bytes long. Packages are not read into memory and have a limit of their own.
            MaxResponseContentBufferSize = 1024 * 1024,
        };
    }

    public async Task<VelopackAssetFeed> GetReleaseFeed(
        IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
    {
        if (_folder.Scheme != Uri.UriSchemeHttps && !(_folder.Scheme == Uri.UriSchemeHttp && _folder.IsLoopback))
        {
            throw new UpdateStoppedException(UpdateState.NotEncrypted);
        }

        // Read twice before it is refused: when a release goes live between the two requests, the signature is already that of the next feed.
        var signed = await ReadFeedIfSignedAsync() ?? await ReadFeedIfSignedAsync() ?? throw new UpdateStoppedException(UpdateState.WrongSignature);
        var feed = Parse(signed);
        foreach (var package in feed.Assets)
        {
            // Velopack does not compare this. Our key signs trial packages too, and one of those may get published by mistake.
            if (!string.Equals(package.PackageId, appId, StringComparison.OrdinalIgnoreCase))
            {
                throw new UpdateStoppedException(UpdateState.ForeignProgram);
            }

            // A plain name only, because it is also the name of the file on this computer.
            if (!PackageName().IsMatch(package.FileName ?? ""))
            {
                throw new UpdateStoppedException(UpdateState.ForeignAddress);
            }

            // Velopack would fall back to SHA-1.
            if (!Sha256().IsMatch(package.SHA256 ?? ""))
            {
                throw new UpdateStoppedException(UpdateState.NoChecksum);
            }
        }

        return feed;
    }

    public async Task DownloadReleaseEntry(
        IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default)
    {
        using var answer = await _http.GetAsync(new Uri(_folder, releaseEntry.FileName), HttpCompletionOption.ResponseHeadersRead, cancelToken);
        EnsureServed(answer, UpdateState.NothingOffered);
        await using var package = await answer.Content.ReadAsStreamAsync(cancelToken);
        // The room is taken at once: a full disk then shows before the download and not near its end.
        await using var file = new FileStream(localFile, new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Options = FileOptions.Asynchronous,
            BufferSize = 0,
            PreallocationSize = releaseEntry.Size,
        });

        using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancelToken, _end.Token);
        // Each time is for a whole buffer, or a server that sends a byte now and then would hold the download without end. This gives up on less than
        // 17 KB a second.
        var buffer = new byte[512 * 1024];
        long received = 0;
        while (true)
        {
            silence.CancelAfter(_patience);
            var read = await ReadAsync(package, buffer, silence.Token);
            if (read == 0)
            {
                return;
            }

            received += read;
            if (received > releaseEntry.Size)
            {
                // Longer than signed, so it is not our package, and one without an end would fill the disk.
                throw new UpdateStoppedException(UpdateState.DamagedPackage);
            }

            await file.WriteAsync(buffer.AsMemory(0, read), cancelToken);
            progress((int)(received * 100 / releaseEntry.Size));
        }
    }

    /// <summary>Breaks off a download that is under way, too.</summary>
    public void Dispose()
    {
        _end.Cancel();
        _http.Dispose();
    }

    /// <summary>The bytes of the feed; null when our key did not sign them.</summary>
    private async Task<byte[]?> ReadFeedIfSignedAsync()
    {
        var feed = await ReadAsync(Feed, UpdateState.NothingOffered);
        var signature = await ReadAsync(Feed + ".sig", UpdateState.NoSignature);
        return _key.Signed(feed, signature) ? feed : null;
    }

    private async Task<byte[]> ReadAsync(string name, UpdateState whenMissing)
    {
        using var answer = await _http.GetAsync(new Uri(_folder, name));
        EnsureServed(answer, whenMissing);
        return await answer.Content.ReadAsByteArrayAsync();
    }

    private static async Task<int> ReadAsync(Stream package, Memory<byte> buffer, CancellationToken cancelToken)
    {
        try
        {
            return await package.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancelToken);
        }
        catch (IOException exception)
        {
            // Otherwise a connection that breaks would look like a disk that refuses the file.
            throw new HttpRequestException("The download broke off.", exception);
        }
    }

    private static void EnsureServed(HttpResponseMessage answer, UpdateState whenMissing)
    {
        if (answer.StatusCode == HttpStatusCode.NotFound)
        {
            throw new UpdateStoppedException(whenMissing);
        }

        // Everything lies in one folder of one server; being sent elsewhere is not ours.
        if ((int)answer.StatusCode is >= 300 and < 400)
        {
            throw new UpdateStoppedException(UpdateState.ForeignAddress);
        }

        answer.EnsureSuccessStatusCode();
    }

    private static VelopackAssetFeed Parse(byte[] feed)
    {
        try
        {
            return VelopackAssetFeed.FromJson(Encoding.UTF8.GetString(feed));
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new UpdateStoppedException(UpdateState.Unreadable);
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.-]*-full\.nupkg\z")]
    private static partial Regex PackageName();

    [GeneratedRegex(@"^[0-9A-F]{64}\z")]
    private static partial Regex Sha256();
}
