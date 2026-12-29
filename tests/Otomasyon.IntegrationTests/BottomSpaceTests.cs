using System.Text.RegularExpressions;
using MudBlazor;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The phone's bottom bar never covers the page (issue 16b fix round, review platform I1–I3): it sits under the popover
/// layer, and every fixed or sticky element pinned to the bottom keeps clear of it through <c>--app-bottom-space</c>.
/// Pages put such elements in app.css, not in inline styles, so this check sees them all. Reads the sources as text, so
/// it cannot see the cascade: whether a rule wins is <see cref="StylesheetOrderTests"/>' part and the browser's (fix round
/// N-3).
/// </summary>
public sealed partial class BottomSpaceTests
{
    private static readonly string Css = File.ReadAllText(Path.Combine(RepoFiles.WebRoot, "css", "app.css"));

    [Fact]
    public void The_bottom_bar_sits_under_dropdowns_and_menus()
    {
        var bar = Rules().Single(r => r.Selector == ".bottom-bar");

        Assert.Contains("z-index: calc(var(--mud-zindex-popover) - 1)", bar.Body, StringComparison.Ordinal);
        Assert.Contains("env(safe-area-inset-left)", bar.Body, StringComparison.Ordinal);
        Assert.Contains("env(safe-area-inset-right)", bar.Body, StringComparison.Ordinal);
    }

    /// <summary>The strip "Yeni sürüm hazır" stands over the page and the bottom bar, and under an open window, whose buttons it covered on a phone.</summary>
    [Fact]
    public void The_new_version_strip_sits_under_the_windows()
    {
        var strip = Rules().Single(r => r.Selector == ".pwa-update");

        Assert.Contains("z-index: var(--mud-zindex-popover, 1200);", strip.Body, StringComparison.Ordinal);
        Assert.True(new ZIndex() is { Popover: 1200 } layers && layers.Popover < layers.Dialog);
    }

    [Fact]
    public void Every_element_pinned_to_the_bottom_keeps_clear_of_the_bar()
    {
        var rules = Rules();
        var pinned = rules
            .Where(r => r.Selector != ".bottom-bar" && PinnedToBottom().IsMatch(r.Body))
            .Select(r => r.Selector)
            .ToList();

        Assert.Contains(".count-bar", pinned);
        Assert.Contains(".phone-fab", pinned);
        foreach (var selector in pinned)
        {
            Assert.True(
                rules.Any(r => r.Selector.Contains(selector, StringComparison.Ordinal) && r.Body.Contains("var(--app-bottom-space", StringComparison.Ordinal)),
                $"{selector} is pinned to the bottom but never moved above the bottom bar (--app-bottom-space).");
        }
    }

    [Fact]
    public void No_page_pins_an_element_with_an_inline_style()
    {
        var inline = Directory.EnumerateFiles(RepoFiles.WebUi, "*.razor", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => InlinePinned().IsMatch(File.ReadAllText(path)))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(inline);
    }

    private static List<(string Selector, string Body)> Rules() =>
        [.. CssRule().Matches(Regex.Replace(Css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline))
            .Select(m => (m.Groups["selector"].Value.Trim(), m.Groups["body"].Value))];

    [GeneratedRegex(@"(?<selector>[^{}]+)\{(?<body>[^{}]*)\}")]
    private static partial Regex CssRule();

    [GeneratedRegex(@"position:\s*(fixed|sticky)[^}]*\bbottom:|\bbottom:[^}]*position:\s*(fixed|sticky)")]
    private static partial Regex PinnedToBottom();

    [GeneratedRegex(@"Style=""[^""]*position:\s*(fixed|sticky)", RegexOptions.IgnoreCase)]
    private static partial Regex InlinePinned();
}
