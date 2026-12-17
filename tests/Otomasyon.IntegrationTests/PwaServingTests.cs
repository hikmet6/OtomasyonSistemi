using System.Net;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the API host really serves for the installable app and Tara (review 16b platform M6): the reader's WebAssembly
/// with the type browsers need to compile it, the manifest, the scripts, and a 404 (never the app's page) for an unknown
/// API address, in any case and for <c>/api</c> itself, which the service worker leaves to the network.
/// </summary>
public sealed class PwaServingTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Theory]
    [InlineData("/lib/zxing-wasm/reader/zxing_reader.wasm", "application/wasm")]
    [InlineData("/manifest.webmanifest", "application/manifest+json")]
    [InlineData("/js/scan.js", "text/javascript")]
    [InlineData("/js/pwa.js", "text/javascript")]
    [InlineData("/lib/zxing-wasm/reader/index.js", "text/javascript")]
    [InlineData("/service-worker.js", "text/javascript")]
    public async Task The_files_of_the_app_and_of_tara_are_served_with_their_type(string path, string type)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/api/nope")]
    [InlineData("/API/nope")]
    [InlineData("/api")]
    public async Task An_unknown_api_address_is_not_found_never_the_apps_page(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("<div id=\"app\">", body, StringComparison.Ordinal);
    }
}
