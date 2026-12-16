using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The installable app (issue 16b, K12): the manifest's fields and real icons whose PNG size matches what the manifest
/// says, a maskable icon, index.html's links to files that exist and a guarded service-worker registration, a published
/// service worker that never caches nor rewrites <c>/api/</c>, and the API host without <c>UseBlazorFrameworkFiles</c>
/// (CLAUDE.md). Reads the files of the repository.
/// </summary>
public sealed partial class PwaManifestTests
{
    private static readonly string Root = FindRoot();

    private static readonly string WebRoot = Path.Combine(Root, "src", "Web", "Otomasyon.Web.Client", "wwwroot");

    [Fact]
    public void The_manifest_keeps_its_id_and_names_the_app_in_turkish()
    {
        using var manifest = Manifest();
        var app = manifest.RootElement;

        Assert.Equal("./", app.GetProperty("id").GetString());
        Assert.Equal("./", app.GetProperty("start_url").GetString());
        Assert.Equal("./", app.GetProperty("scope").GetString());
        Assert.Equal("tr", app.GetProperty("lang").GetString());
        Assert.Equal("standalone", app.GetProperty("display").GetString());
        Assert.Equal("any", app.GetProperty("orientation").GetString());
        Assert.Matches("^#[0-9a-fA-F]{6}$", app.GetProperty("theme_color").GetString());
        Assert.Matches("^#[0-9a-fA-F]{6}$", app.GetProperty("background_color").GetString());
        Assert.False(string.IsNullOrWhiteSpace(app.GetProperty("name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(app.GetProperty("short_name").GetString()));
    }

    [Fact]
    public void Every_manifest_icon_is_a_png_of_the_size_it_declares()
    {
        using var manifest = Manifest();
        var icons = manifest.RootElement.GetProperty("icons").EnumerateArray().ToList();

        Assert.NotEmpty(icons);
        foreach (var icon in icons)
        {
            var src = icon.GetProperty("src").GetString()!;
            var sizes = icon.GetProperty("sizes").GetString()!.Split('x');
            Assert.Equal("image/png", icon.GetProperty("type").GetString());
            Assert.Equal((int.Parse(sizes[0]), int.Parse(sizes[1])), PngSize(Path.Combine(WebRoot, src)));
        }
    }

    [Fact]
    public void The_manifest_has_192_and_512_icons_and_a_maskable_one()
    {
        using var manifest = Manifest();
        var icons = manifest.RootElement.GetProperty("icons").EnumerateArray()
            .Select(i => (Sizes: i.GetProperty("sizes").GetString(), Purpose: i.TryGetProperty("purpose", out var p) ? p.GetString() : "any"))
            .ToList();

        Assert.Contains(("192x192", "any"), icons);
        Assert.Contains(("512x512", "any"), icons);
        Assert.Contains(("512x512", "maskable"), icons);
    }

    [Fact]
    public void Index_html_links_files_that_exist_and_carries_the_home_screen_tags()
    {
        var html = File.ReadAllText(Path.Combine(WebRoot, "index.html"));
        var links = LinkHref().Matches(Regex.Replace(html, "<!--.*?-->", string.Empty, RegexOptions.Singleline)).Select(m => m.Groups["href"].Value).ToList();

        foreach (var href in links.Where(h => !h.StartsWith("_content/", StringComparison.Ordinal) && !h.Contains("{", StringComparison.Ordinal)))
        {
            Assert.True(File.Exists(Path.Combine(WebRoot, href)), $"index.html links {href}, which is not in wwwroot.");
        }

        Assert.Contains("viewport-fit=cover", html, StringComparison.Ordinal);
        Assert.Matches("<meta name=\"theme-color\" content=\"#[0-9a-fA-F]{6}\"", html);
        Assert.Contains("<meta name=\"apple-mobile-web-app-capable\" content=\"yes\"", html, StringComparison.Ordinal);
        Assert.Contains("<meta name=\"apple-mobile-web-app-title\"", html, StringComparison.Ordinal);
        Assert.Contains("<meta name=\"apple-mobile-web-app-status-bar-style\"", html, StringComparison.Ordinal);
        Assert.Contains("rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"apple-touch-icon.png\"", html, StringComparison.Ordinal);
        Assert.Contains("rel=\"icon\" type=\"image/png\" href=\"favicon.png\"", html, StringComparison.Ordinal);
        Assert.Equal((180, 180), PngSize(Path.Combine(WebRoot, "apple-touch-icon.png")));
    }

    [Fact]
    public void The_service_worker_is_registered_only_where_the_browser_has_one()
    {
        var html = File.ReadAllText(Path.Combine(WebRoot, "index.html"));
        var script = File.ReadAllText(Path.Combine(WebRoot, "js", "pwa.js"));

        Assert.DoesNotContain("navigator.serviceWorker.register", html, StringComparison.Ordinal);
        Assert.Contains("<script src=\"js/pwa.js\"></script>", html, StringComparison.Ordinal);
        var guard = script.IndexOf("if ('serviceWorker' in navigator)", StringComparison.Ordinal);
        Assert.True(guard >= 0, "pwa.js must check for navigator.serviceWorker before registering.");
        Assert.True(script.IndexOf("navigator.serviceWorker.register", StringComparison.Ordinal) > guard);
    }

    [Fact]
    public void A_new_version_waits_for_the_user_to_choose_yenile()
    {
        var script = File.ReadAllText(Path.Combine(WebRoot, "js", "pwa.js"));
        var worker = File.ReadAllText(Path.Combine(WebRoot, "service-worker.published.js"));

        Assert.Contains("Yeni sürüm hazır", script, StringComparison.Ordinal);
        Assert.Contains("updatefound", script, StringComparison.Ordinal);
        Assert.Contains("postMessage('skipWaiting')", script, StringComparison.Ordinal);
        Assert.Contains("event.data === 'skipWaiting'", worker, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(worker, @"skipWaiting\(\)"));
    }

    [Fact]
    public void The_published_service_worker_never_caches_nor_rewrites_the_api()
    {
        var worker = File.ReadAllText(Path.Combine(WebRoot, "service-worker.published.js"));
        var fetch = worker[worker.IndexOf("async function onFetch", StringComparison.Ordinal)..];
        var apiCheck = fetch.IndexOf("'/api/'", StringComparison.Ordinal);

        Assert.True(apiCheck >= 0, "onFetch must send every /api/ request to the network.");
        Assert.True(apiCheck < fetch.IndexOf("index.html", StringComparison.Ordinal), "the /api/ check must come before the index.html fallback.");
        Assert.True(apiCheck < fetch.IndexOf("cache.match", StringComparison.Ordinal), "the /api/ check must come before the cache.");
        Assert.DoesNotContain("cache.put", worker, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(worker, @"cache\.addAll\(assetsRequests\)"));
        Assert.Contains("integrity: asset.hash", worker, StringComparison.Ordinal);
    }

    [Fact]
    public void The_development_service_worker_does_nothing()
    {
        var worker = File.ReadAllText(Path.Combine(WebRoot, "service-worker.js"));

        Assert.DoesNotContain("caches", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("respondWith", worker, StringComparison.Ordinal);
    }

    [Fact]
    public void The_api_host_serves_the_client_without_use_blazor_framework_files()
    {
        var program = File.ReadAllLines(Path.Combine(Root, "src", "Host", "Otomasyon.Api", "Program.cs"));
        var code = program.Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)).ToList();

        Assert.DoesNotContain(code, line => line.Contains("UseBlazorFrameworkFiles(", StringComparison.Ordinal));
        Assert.Contains(code, line => line.Contains("MapStaticAssets()", StringComparison.Ordinal));
    }

    private static JsonDocument Manifest() => JsonDocument.Parse(File.ReadAllText(Path.Combine(WebRoot, "manifest.webmanifest")));

    /// <summary>The width and height of a PNG, from its IHDR chunk.</summary>
    private static (int Width, int Height) PngSize(string path)
    {
        Assert.True(File.Exists(path), $"{path} is missing.");
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 24 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), $"{path} is not a PNG.");
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(bytes, 12, 4));
        return (BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Otomasyon.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (Otomasyon.slnx) was not found above the test's folder.");
    }

    [GeneratedRegex("<link[^>]*\\bhref=\"(?<href>[^\"]+)\"")]
    private static partial Regex LinkHref();
}
