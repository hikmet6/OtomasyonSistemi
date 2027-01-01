using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What a release offers the computers under <c>/masaustu/</c> (ADR 0035), to somebody who has not signed in: the files of the package, by their names, and
/// one sentence for everything else, never the page of the web application.
/// </summary>
public sealed class DesktopPackageTests(DesktopPackageTests.ReleaseFactory factory) : IClassFixture<DesktopPackageTests.ReleaseFactory>
{
    private const string Setup = "/masaustu/Otomasyon-Kurulum.exe";

    private const string Package = "/masaustu/OtomasyonMasaustu-2027.101.903-full.nupkg";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/masaustu/releases.win.json", "no-cache")]
    [InlineData("/masaustu/releases.win.json.sig", "no-cache")]
    [InlineData(Setup, "no-cache")]
    [InlineData(Package, "public, max-age=31536000, immutable")]
    public async Task The_files_of_the_package_are_sent_as_they_are(string path, string cacheControl)
    {
        using var client = factory.CreateClient();

        using var answer = await client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(ReleaseFactory.Content(path), await answer.Content.ReadAsStringAsync(Ct));
        Assert.Equal(cacheControl, Assert.Single(answer.Headers.GetValues("Cache-Control")));
    }

    [Theory]
    [InlineData("/masaustu")]
    [InlineData("/masaustu/")]
    [InlineData("/Masaustu/")]
    public async Task The_address_to_type_leads_to_the_setup(string path)
    {
        using var client = factory.CreateClient();
        foreach (var method in (HttpMethod[])[HttpMethod.Get, HttpMethod.Head])
        {
            using var answer = await client.SendAsync(new HttpRequestMessage(method, path), Ct);

            Assert.Equal((HttpStatusCode.Redirect, Setup), (answer.StatusCode, answer.Headers.Location?.OriginalString));
        }
    }

    [Fact]
    public async Task A_part_of_a_file_and_its_size_can_be_asked_for()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Package);
        request.Headers.Range = new RangeHeaderValue(3, 7);

        using var part = await client.SendAsync(request, Ct);
        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, Package), Ct);

        var whole = ReleaseFactory.Content(Package);
        Assert.Equal((HttpStatusCode.PartialContent, whole[3..8]), (part.StatusCode, await part.Content.ReadAsStringAsync(Ct)));
        Assert.Equal((HttpStatusCode.OK, whole.Length), (head.StatusCode, head.Content.Headers.ContentLength));
        Assert.Empty(await head.Content.ReadAsByteArrayAsync(Ct));
    }

    /// <summary>
    /// The setup has one name in every release, and after a way back of the server it is the older one: a browser that still has the newer one, whole or
    /// in part, gets the other file and not a word that its own is good.
    /// </summary>
    [Fact]
    public async Task A_setup_that_was_replaced_by_an_older_one_is_sent_anew()
    {
        using var client = factory.CreateClient();
        using var before = await client.GetAsync(Setup, Ct);
        factory.Age(Setup);

        using var again = new HttpRequestMessage(HttpMethod.Get, Setup);
        again.Headers.IfNoneMatch.Add(before.Headers.ETag!);
        again.Headers.IfModifiedSince = before.Content.Headers.LastModified;
        using var whole = await client.SendAsync(again, Ct);
        using var goOn = new HttpRequestMessage(HttpMethod.Get, Setup);
        goOn.Headers.Range = new RangeHeaderValue(5, null);
        goOn.Headers.IfRange = new RangeConditionHeaderValue(before.Headers.ETag!);
        using var rest = await client.SendAsync(goOn, Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (whole.StatusCode, rest.StatusCode));
    }

    [Fact]
    public async Task A_setup_that_is_still_the_same_is_not_sent_twice()
    {
        using var client = factory.CreateClient();
        using var before = await client.GetAsync(Setup, Ct);
        using var again = new HttpRequestMessage(HttpMethod.Get, Setup);
        again.Headers.IfNoneMatch.Add(before.Headers.ETag!);

        using var answer = await client.SendAsync(again, Ct);

        Assert.Equal(HttpStatusCode.NotModified, answer.StatusCode);
    }

    /// <summary>A package of another version, files that lie beside the package, files of the release, and no list of what is there.</summary>
    [Theory]
    [InlineData("/masaustu/OtomasyonMasaustu-2027.102.1-full.nupkg")]
    [InlineData("/masaustu/RELEASES")]
    [InlineData("/masaustu/baska/releases.win.json")]
    [InlineData("/masaustu/..%2Fgizli-full.nupkg")]
    [InlineData("/masaustu/..%5Cgizli-full.nupkg")]
    [InlineData("/masaustu/%2e%2e%5cgizli-full.nupkg")]
    public async Task Nothing_else_is_sent(string path)
    {
        using var client = factory.CreateClient();

        await AssertMissingAsync(client, path);
    }

    [Theory]
    [InlineData("/masaustu")]
    [InlineData("/masaustu/")]
    [InlineData("/masaustu/releases.win.json")]
    [InlineData(Setup)]
    [InlineData(Package)]
    public async Task A_release_without_the_package_says_so(string path)
    {
        await using var without = new OtomasyonApiFactory();
        using var client = without.CreateClient();

        await AssertMissingAsync(client, path);
    }

    private static async Task AssertMissingAsync(HttpClient client, string path)
    {
        using var answer = await client.GetAsync(path, Ct);

        Assert.Equal((HttpStatusCode.NotFound, "text/plain"), (answer.StatusCode, answer.Content.Headers.ContentType?.MediaType));
        Assert.Equal("Masaüstü programı bu adreste yok; henüz yayınlanmamış olabilir.", await answer.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>A release with a package in it. Each file says its own name.</summary>
    public sealed class ReleaseFactory : OtomasyonApiFactory
    {
        private readonly string _release = Directory.CreateTempSubdirectory("otomasyon-release-").FullName;

        public ReleaseFactory()
        {
            ClientOptions.AllowAutoRedirect = false;
            foreach (var file in (string[])["masaustu/releases.win.json", "masaustu/releases.win.json.sig", $".{Setup}", $".{Package}", "masaustu/RELEASES", "masaustu/baska/releases.win.json", "gizli-full.nupkg"])
            {
                var path = Path.Combine(_release, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, Content(file));
            }
        }

        /// <summary>The file is now one of an hour earlier, with other bytes as far as anybody can tell from outside.</summary>
        public void Age(string path)
        {
            var file = new FileInfo(Path.Combine(_release, $".{path}"));
            file.LastWriteTimeUtc = file.LastWriteTimeUtc.AddHours(-1);
        }

        public static string Content(string path) => $"this is {Path.GetFileName(path)}";

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            Directory.Delete(_release, recursive: true);
        }

        /// <summary>Only the files are the release's: the settings are still those of the tests.</summary>
        protected override IHost CreateHost(IHostBuilder builder)
        {
            var host = base.CreateHost(builder);
            host.Services.GetRequiredService<IWebHostEnvironment>().ContentRootFileProvider = new PhysicalFileProvider(_release);
            return host;
        }
    }
}
