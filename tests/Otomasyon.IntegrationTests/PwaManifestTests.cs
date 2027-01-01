using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The installable app (issue 16b, K12): the manifest's fields and real icons whose PNG size matches what the manifest
/// says, a maskable icon, index.html's links to files that exist and a guarded service-worker registration, a published
/// service worker that never caches nor rewrites <c>/api/</c> and leaves <c>/masaustu/</c> alone, and the API host without <c>UseBlazorFrameworkFiles</c>
/// (CLAUDE.md). Reads the files of the repository as text, so the script checks pin their shape, not their behaviour;
/// <see cref="PwaServingTests"/> asks the real host (fix round N-3).
/// </summary>
public sealed partial class PwaManifestTests
{
    private static readonly string Root = RepoFiles.Root;

    private static readonly string WebRoot = RepoFiles.WebRoot;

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
        Assert.Single(Regex.Matches(worker, @"skipWaiting\(\)"));
        Assert.Matches(SkipWaitingOnlyOnTheMessage(), worker);
    }

    [Fact]
    public void Another_tab_that_took_the_new_version_leaves_a_reload_offer_here()
    {
        var script = File.ReadAllText(Path.Combine(WebRoot, "js", "pwa.js"));
        var change = script[script.IndexOf("addEventListener('controllerchange'", StringComparison.Ordinal)..];

        Assert.Matches(@"if \(reloading\) \{\s*window\.location\.reload\(\);\s*\} else \{", change);
        Assert.Contains("Yeni sürüm etkin", change, StringComparison.Ordinal);
        Assert.Contains("registration.update()", script, StringComparison.Ordinal);
    }

    [Fact]
    public void The_manifest_and_the_page_have_the_same_theme_colour()
    {
        using var manifest = Manifest();
        var html = File.ReadAllText(Path.Combine(WebRoot, "index.html"));

        var meta = Regex.Match(html, "<meta name=\"theme-color\" content=\"(?<color>#[0-9a-fA-F]{6})\"");
        Assert.True(meta.Success, "index.html has no theme-color.");
        Assert.Equal(manifest.RootElement.GetProperty("theme_color").GetString(), meta.Groups["color"].Value, ignoreCase: true);
    }

    [Fact]
    public void The_published_service_worker_never_caches_nor_rewrites_the_api()
    {
        var worker = File.ReadAllText(Path.Combine(WebRoot, "service-worker.published.js"));
        var fetch = worker[worker.IndexOf("async function onFetch", StringComparison.Ordinal)..];
        var check = ApiToTheNetwork().Match(fetch);

        Assert.True(check.Success, "onFetch must return fetch(event.request) for /api and /api/... in any case.");
        Assert.Contains("const path = address.pathname.toLowerCase();", fetch[..check.Index], StringComparison.Ordinal);
        Assert.True(check.Index < fetch.IndexOf("index.html", StringComparison.Ordinal), "the /api check must come before the index.html fallback.");
        Assert.True(check.Index < fetch.IndexOf("cache.match", StringComparison.Ordinal), "the /api check must come before the cache.");
        Assert.DoesNotContain("cache.put", worker, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(worker, @"cache\.addAll\(assetsRequests\)"));
        Assert.Contains("integrity: asset.hash", worker, StringComparison.Ordinal);
    }

    /// <summary>Tried in Edge with the published files: the address starts the download, or shows the server's sentence when it has no package.</summary>
    [Fact]
    public void The_published_service_worker_leaves_the_desktop_apps_package_to_the_browser()
    {
        var worker = File.ReadAllText(Path.Combine(WebRoot, "service-worker.published.js"));

        Assert.Single(Regex.Matches(worker, @"respondWith\("));
        Assert.Matches(AnswersAllButTheDesktopAppsPackage(), worker);
    }

    [Fact]
    public void The_development_service_worker_caches_nothing_but_lets_a_waiting_version_take_over()
    {
        var worker = File.ReadAllText(Path.Combine(WebRoot, "service-worker.js"));

        Assert.DoesNotContain("caches", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("respondWith", worker, StringComparison.Ordinal);

        // A worker from an earlier visit may still wait; pwa.js offers Yenile, which needs this answer (browser re-check).
        Assert.Single(Regex.Matches(worker, @"skipWaiting\(\)"));
        Assert.Matches(SkipWaitingOnlyOnTheMessage(), worker);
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

    [GeneratedRegex(@"if \(address\.origin === self\.origin && \(path === '/api' \|\| path\.startsWith\('/api/'\)\)\) \{\s*return fetch\(event\.request\);\s*\}")]
    private static partial Regex ApiToTheNetwork();

    [GeneratedRegex(@"if \(address\.origin !== self\.origin \|\| !/\^\\/masaustu\(\\/\|\$\)/i\.test\(address\.pathname\)\) \{\s*event\.respondWith\(onFetch\(event\)\);\s*\}")]
    private static partial Regex AnswersAllButTheDesktopAppsPackage();

    [GeneratedRegex(@"self\.addEventListener\('message', event => \{\s*if \(event\.data === 'skipWaiting'\) \{\s*self\.skipWaiting\(\);\s*\}\s*\}\);")]
    private static partial Regex SkipWaitingOnlyOnTheMessage();

    [GeneratedRegex("<link[^>]*\\bhref=\"(?<href>[^\"]+)\"")]
    private static partial Regex LinkHref();
}
