using Microsoft.AspNetCore.Components;
using Otomasyon.Desktop.Pages;
using Otomasyon.IntegrationTests;
using Otomasyon.Web.Ui.Layout;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>The slim bar above a shared screen.</summary>
public sealed class DesktopLayoutTests
{
    [Theory]
    [InlineData("/urun-kartlari", 1)]
    [InlineData("/siparisler?durum=toplanacak", 1)]
    // The home view has a large one of its own.
    [InlineData("/", 0)]
    [InlineData("/?a=1", 0)]
    public async Task The_search_stands_above_every_screen_but_the_home_view(string address, int searches)
    {
        await using var screen = PageStage.At(address);

        await ShowAsync(screen);

        Assert.Equal(searches, screen.Parts<GlobalSearch>().Count);
        Assert.Single(screen.Parts<LocationPicker>());
        // Most pages have no "Yenile", of which the web speaks here.
        Assert.Equal(PageTexts.Cut, Assert.Single(screen.Parts<LiveStatus>()).Text);
        Assert.DoesNotContain("Yenile ", PageTexts.Cut, StringComparison.Ordinal);
    }

    /// <summary>The location, the counts and the live connection are the workspace's: a hundred tabs must not ask a hundred times.</summary>
    [Fact]
    public async Task It_asks_the_server_for_nothing()
    {
        await using var screen = PageStage.At("/urun-kartlari");

        await ShowAsync(screen);

        Assert.Equal(0, screen.Service<SilentServer>().Asked);
    }

    [Fact]
    public async Task Only_the_screen_itself_reaches_the_paper()
    {
        await using var screen = PageStage.At("/urun-kartlari");

        var html = await ShowAsync(screen);

        Assert.Matches("""(?s)^\s*<div class="no-print">.*</div>\s*<header class="page-bar no-print">.*</header>\s*<main class="app-content">ekran</main>\s*$""", html);
    }

    private static async Task<string> ShowAsync(ComponentRenderer screen) =>
        await screen.HtmlAsync(await screen.ShowAsync<DesktopLayout>(new() { [nameof(DesktopLayout.Body)] = (RenderFragment)(builder => builder.AddContent(0, "ekran")) }));
}
