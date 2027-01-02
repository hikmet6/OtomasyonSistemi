using System.Globalization;
using System.Text.RegularExpressions;
using MudBlazor;
using MudBlazor.Utilities;
using Otomasyon.Desktop.Pages;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>The colours stand twice, in the theme and in the style sheet, because neither can read the other; and everything written in them must be readable.</summary>
public sealed class DesktopThemeTests
{
    private const string White = "#FFFFFF";

    private static readonly string Css = PageStage.File("css/desktop.css");

    private static readonly IReadOnlyDictionary<string, string> Sheet = Regex.Matches(Css, "--desk-([a-z-]+): (#[0-9A-F]{6});")
        .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);

    [Fact]
    public void The_style_sheet_has_the_colours_of_the_theme()
    {
        Assert.Equal(DesktopTheme.Navy, Sheet["navy"]);
        Assert.Equal(DesktopTheme.Accent, Sheet["accent"]);
        Assert.Equal(DesktopTheme.Page, Sheet["page"]);
        Assert.Equal(DesktopTheme.Line, Sheet["line"]);
        Assert.Equal(DesktopTheme.Text, Sheet["text"]);
        Assert.Equal(DesktopTheme.QuietText, Sheet["text-quiet"]);
        Assert.Equal(DesktopTheme.Error, Sheet["error"]);
    }

    /// <summary>A paper takes from the page around it what its own style does not say. In the web that is MudBlazor's theme, which the web does not change.</summary>
    [Fact]
    public void A_paper_has_the_letters_of_the_web()
    {
        var web = new MudTheme();
        var letters = web.Typography.Default;
        var paper = Regex.Match(Css, @"\.a4-sheet,\s+\.label-page,\s+\.putaway-print \{([^}]*)\}").Groups[1].Value;
        paper = Regex.Replace(paper, @"/\*.*?\*/", "");

        Assert.Equal(
            [
                $"color: {web.PaletteLight.TextPrimary.ToString(MudColorOutputFormats.Hex)}", $"font-family: {string.Join(", ", letters.FontFamily!)}", $"font-size: {letters.FontSize}",
                $"font-weight: {letters.FontWeight}", $"line-height: {letters.LineHeight}", $"letter-spacing: calc({letters.FontSize} * {letters.LetterSpacing![..^2]})",
            ],
            paper.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>A shelving list is no sheet of its own: it is printed in its page, and the web's has an edge of 16 pixels. Without it every line would stand 4 mm further left.</summary>
    [Fact]
    public void A_list_printed_in_its_page_has_the_edge_of_the_web() =>
        Assert.Matches(@"@media print \{\s+\.app-content \{\s+padding: 16px;\s+\}", Css);

    /// <summary>On a white field or table and on the ground of the page; 4.5:1 is what the web's accessibility rules (WCAG 2, AA) ask of text.</summary>
    [Theory]
    [InlineData(DesktopTheme.Text)]
    [InlineData(DesktopTheme.QuietText)]
    [InlineData(DesktopTheme.Accent)]
    [InlineData(DesktopTheme.Error)]
    [InlineData(DesktopTheme.Warning)]
    [InlineData(DesktopTheme.Success)]
    [InlineData(DesktopTheme.Info)]
    public void Words_can_be_read(string colour)
    {
        Assert.InRange(Contrast(colour, White), 4.5, 21);
        Assert.InRange(Contrast(colour, DesktopTheme.Page), 4.5, 21);
    }

    [Theory]
    [InlineData("navy")]
    [InlineData("navy-light")]
    [InlineData("panel-head")]
    public void White_words_can_be_read_on_a_dark_ground(string ground) => Assert.InRange(Contrast(Sheet[ground], White), 4.5, 21);

    [Fact]
    public void The_edge_of_a_field_and_a_star_can_be_seen()
    {
        AssertSeen(DesktopTheme.Edge);
        AssertSeen(Sheet["star"]);
    }

    [Fact]
    public void Every_group_of_screens_has_a_colour_of_its_own_that_can_be_seen()
    {
        var colours = Enum.GetNames<ScreenGroup>().Select(group => Regex.Match(Css, $$"""\[data-group="{{group}}"\] \{\s*--group: (#[0-9A-F]{6});""").Groups[1].Value).ToList();

        Assert.All(colours, AssertSeen);
        Assert.Equal(colours.Count, colours.Distinct().Count());
    }

    /// <summary>3:1 is asked of an icon and of an edge.</summary>
    private static void AssertSeen(string colour)
    {
        Assert.InRange(Contrast(colour, White), 3, 21);
        Assert.InRange(Contrast(colour, DesktopTheme.Page), 3, 21);
    }

    /// <summary>The ratio of WCAG 2: the lighter of the two over the darker, as the eye takes them.</summary>
    private static double Contrast(string one, string other)
    {
        var (a, b) = (Light(one), Light(other));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Light(string colour)
    {
        var parts = new[] { 1, 3, 5 }
            .Select(at => int.Parse(colour.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0)
            .Select(part => part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4))
            .ToArray();
        return (0.2126 * parts[0]) + (0.7152 * parts[1]) + (0.0722 * parts[2]);
    }
}
