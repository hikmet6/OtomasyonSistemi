using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

using Otomasyon.Desktop.Update;

using Velopack;
using Velopack.Logging;

namespace Otomasyon.Desktop.Tests.Update;

/// <summary>What the source itself does with a server; what becomes of it in the program is in <see cref="ProgramUpdatesTests"/>.</summary>
public sealed class SignedUpdateSourceTests : IDisposable
{
    private static readonly IVelopackLogger NoLog = new NullVelopackLogger();

    private readonly UpdateTrial _trial = new();

    public void Dispose() => _trial.Dispose();

    /// <summary>The feed and its signature are two requests. A release that goes live between them leaves the new signature beside the old feed.</summary>
    [Fact]
    public async Task A_release_that_goes_live_between_the_two_requests_is_not_taken_for_a_forgery()
    {
        _trial.Offer(UpdateTrial.Older);
        _trial.Server.Before = (name, _) =>
        {
            if (name == "releases.win.json.sig" && _trial.Server.Requests.Count == 2)
            {
                _trial.Offer(UpdateTrial.Newer);
            }

            return Task.FromResult(false);
        };

        Assert.Equal(UpdateTrial.Newer, Assert.Single((await ReadAsync()).Assets).Version.ToString());
    }

    /// <summary>A package name is also the name of a file on this computer.</summary>
    [Theory]
    [InlineData("https://baska.example/OtomasyonDeneme-2027.101.903-full.nupkg")]
    [InlineData("//baska.example/OtomasyonDeneme-2027.101.903-full.nupkg")]
    [InlineData("/OtomasyonDeneme-2027.101.903-full.nupkg")]
    [InlineData("../OtomasyonDeneme-2027.101.903-full.nupkg")]
    [InlineData("..\\OtomasyonDeneme-2027.101.903-full.nupkg")]
    [InlineData("alt/OtomasyonDeneme-2027.101.903-full.nupkg")]
    [InlineData("C:\\OtomasyonDeneme-2027.101.903-full.nupkg")]
    [InlineData("OtomasyonDeneme-2027.101.903-full.nupkg:akis")]
    [InlineData("OtomasyonDeneme-2027.101.903-full.nupkg\n")]
    [InlineData("OtomasyonDeneme-2027.101.903-delta.nupkg")]
    [InlineData("OtomasyonDeneme-win-Setup.exe")]
    [InlineData("")]
    public async Task A_package_that_lies_elsewhere_or_is_no_full_package_is_refused(string name)
    {
        _trial.Offer(UpdateTrial.Newer, name: name);

        Assert.Equal(UpdateState.ForeignAddress, await StoppedAsync(ReadAsync));
    }

    /// <summary>Signed by us all the same: a trial package that was published by mistake.</summary>
    [Theory]
    [InlineData("BaskaProgram")]
    [InlineData("")]
    public async Task A_package_of_another_program_is_refused(string id)
    {
        _trial.Offer(UpdateTrial.Newer, id: id);

        Assert.Equal(UpdateState.ForeignProgram, await StoppedAsync(ReadAsync));
    }

    [Fact]
    public async Task A_package_that_names_no_program_is_refused()
    {
        _trial.OfferFeed(Encoding.UTF8.GetBytes(
            $$"""{"Assets":[{"Version":"{{UpdateTrial.Newer}}","Type":"Full","FileName":"{{UpdateTrial.NameOf(UpdateTrial.Newer)}}","SHA256":"{{new string('A', 64)}}","Size":1}]}"""));

        Assert.Equal(UpdateState.ForeignProgram, await StoppedAsync(ReadAsync));
    }

    /// <summary>The feed is read into memory before its signature is checked.</summary>
    [Fact]
    public async Task A_feed_of_more_than_a_megabyte_is_not_read()
    {
        _trial.OfferFeed([.. """{"Assets":[]}"""u8, .. Enumerable.Repeat((byte)' ', 1024 * 1024)]);

        await Assert.ThrowsAsync<HttpRequestException>(ReadAsync);
    }

    [Theory]
    [InlineData("releases.win.json")]
    [InlineData("releases.win.json.sig")]
    public async Task A_feed_that_comes_a_byte_now_and_then_is_given_up(string slow)
    {
        _trial.Offer(UpdateTrial.Newer);
        _trial.Server.Before = (name, answer) => name == slow ? DripAsync(answer, 1000) : Task.FromResult(false);
        using var source = new SignedUpdateSource(_trial.Server.Address, _trial.Key, TimeSpan.FromMilliseconds(500));

        await AssertGivenUpAsync(() => source.GetReleaseFeed(NoLog, "OtomasyonDeneme", "win"));
    }

    /// <summary>Velopack would compare SHA-1 instead, or nothing that fits.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("0123")]
    public async Task A_package_without_a_sha256_is_refused(string sha256)
    {
        _trial.Offer(UpdateTrial.Newer, sha256: sha256);

        Assert.Equal(UpdateState.NoChecksum, await StoppedAsync(ReadAsync));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<!DOCTYPE html><title>Otomasyon</title>")]
    [InlineData("""{"Assets":[{"PackageId":"OtomasyonDeneme","Version":"yeni"}]}""")]
    public async Task A_signed_feed_that_cannot_be_read_is_refused(string feed)
    {
        _trial.OfferFeed(Encoding.UTF8.GetBytes(feed));

        Assert.Equal(UpdateState.Unreadable, await StoppedAsync(ReadAsync));
    }

    /// <summary>192.0.2.0/24 is set aside for examples; nobody answers there. Refused before a word is said, so this does not wait for an answer.</summary>
    [Theory]
    [InlineData("http://192.0.2.1/")]
    [InlineData("http://otomasyon.example/")]
    public async Task Without_encryption_no_other_computer_is_asked(string server)
    {
        var watch = Stopwatch.StartNew();
        using var source = new SignedUpdateSource(new Uri(server), _trial.Key, TimeSpan.FromSeconds(30));

        Assert.Equal(UpdateState.NotEncrypted, await StoppedAsync(() => source.GetReleaseFeed(NoLog, "OtomasyonDeneme", "win")));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"It took {watch.Elapsed}.");
    }

    [Theory]
    [InlineData("releases.win.json")]
    [InlineData("releases.win.json.sig")]
    [InlineData("OtomasyonDeneme-2027.101.903-full.nupkg")]
    public async Task A_server_that_sends_the_program_elsewhere_is_not_followed(string redirected)
    {
        _trial.Offer(UpdateTrial.Newer);
        using var elsewhere = new FeedServer();
        _trial.Server.Before = async (name, answer) =>
        {
            if (name != redirected)
            {
                return false;
            }

            await FeedServer.WriteHeadAsync(answer, "302 Found", $"Location: {elsewhere.Address}masaustu/{name}", "Content-Length: 0");
            return true;
        };

        Assert.Equal(UpdateState.ForeignAddress, await StoppedAsync(async () => await DownloadAsync(Assert.Single((await ReadAsync()).Assets))));
        Assert.Empty(elsewhere.Requests);
    }

    /// <summary>Also one that has no end; the file would take the whole disk.</summary>
    [Fact]
    public async Task A_package_longer_than_signed_is_cut_off()
    {
        _trial.Offer(UpdateTrial.Newer, size: 1000);

        Assert.Equal(UpdateState.DamagedPackage, await StoppedAsync(async () => await DownloadAsync(Assert.Single((await ReadAsync()).Assets))));
    }

    [Fact]
    public async Task A_server_that_falls_silent_in_the_middle_is_given_up()
    {
        _trial.Offer(UpdateTrial.Newer);
        var package = Assert.Single((await ReadAsync()).Assets);
        _trial.Server.Before = async (_, answer) =>
        {
            await FeedServer.WriteHeadAsync(answer, "200 OK", $"Content-Length: {package.Size}");
            await answer.WriteAsync(new byte[1000]);
            await Task.Delay(TimeSpan.FromSeconds(20));
            return true;
        };

        await AssertGivenUpAsync(() => DownloadAsync(package));
    }

    /// <summary>Every further check would join this one, so the program would hear of no other version.</summary>
    [Fact]
    public async Task A_package_that_comes_a_byte_now_and_then_is_given_up()
    {
        _trial.Offer(UpdateTrial.Newer);
        var package = Assert.Single((await ReadAsync()).Assets);
        _trial.Server.Before = (_, answer) => DripAsync(answer, package.Size);

        await AssertGivenUpAsync(() => DownloadAsync(package));
    }

    /// <summary>Never silent for long, and never done either: for twenty seconds.</summary>
    private static async Task<bool> DripAsync(NetworkStream answer, long length)
    {
        await FeedServer.WriteHeadAsync(answer, "200 OK", $"Content-Length: {length}");
        for (var sent = 0; sent < 200; sent++)
        {
            await answer.WriteAsync(new byte[1]);
            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        return true;
    }

    private static async Task AssertGivenUpAsync(Func<Task> work)
    {
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(work);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"It took {watch.Elapsed}.");
    }

    private static async Task<UpdateState> StoppedAsync(Func<Task> work) => (await Assert.ThrowsAsync<UpdateStoppedException>(work)).State;

    private async Task<VelopackAssetFeed> ReadAsync()
    {
        using var source = new SignedUpdateSource(_trial.Server.Address, _trial.Key, TimeSpan.FromSeconds(30));
        return await source.GetReleaseFeed(NoLog, "OtomasyonDeneme", "win");
    }

    private async Task DownloadAsync(VelopackAsset package)
    {
        using var source = new SignedUpdateSource(_trial.Server.Address, _trial.Key, TimeSpan.FromMilliseconds(500));
        await source.DownloadReleaseEntry(NoLog, package, _trial.Stored(UpdateTrial.Newer) + ".partial", _ => { }, TestContext.Current.CancellationToken);
    }
}
