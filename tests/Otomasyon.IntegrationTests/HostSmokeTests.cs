using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The API host serves both the HTTP API and the Blazor WebAssembly client from one origin,
/// so the client can use cookie authentication without CORS.
/// </summary>
public sealed class HostSmokeTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string ClientShellMarker = "<div id=\"app\">";

    [Fact]
    public async Task Health_endpoint_reports_ok()
    {
        using var client = factory.CreateClient();

        var health = await client.GetFromJsonAsync<HealthResponse>("/api/health", TestContext.Current.CancellationToken);

        Assert.Equal("ok", health?.Status);
    }

    [Fact]
    public async Task Root_serves_the_web_client_shell()
    {
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/", TestContext.Current.CancellationToken);

        Assert.Contains(ClientShellMarker, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Served_shell_has_its_asset_placeholders_resolved()
    {
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/", TestContext.Current.CancellationToken);

        // The template's index.html carries "#[.{fingerprint}]" placeholders that the build replaces;
        // serving the raw file would leave the browser unable to load the Blazor runtime.
        Assert.DoesNotContain("{fingerprint}", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Blazor_runtime_script_referenced_by_the_shell_is_served()
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/", TestContext.Current.CancellationToken);
        var script = Regex.Match(html, "<script src=\"(?<src>_framework/blazor\\.webassembly[^\"]*\\.js)\"");
        Assert.True(script.Success, "The shell does not reference the Blazor WebAssembly runtime script.");

        using var response = await client.GetAsync("/" + script.Groups["src"].Value, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.EndsWith("javascript", response.Content.Headers.ContentType?.MediaType, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Client_side_routes_fall_back_to_the_web_client_shell()
    {
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/stok/urun-ara", TestContext.Current.CancellationToken);

        Assert.Contains(ClientShellMarker, html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/stok/urun-ara")]
    public async Task The_shell_is_asked_for_again_every_time_so_a_new_version_is_seen(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Unknown_api_routes_return_not_found_instead_of_the_client_shell()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/does-not-exist", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private sealed record HealthResponse(string Status);
}
