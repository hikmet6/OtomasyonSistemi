using System.Globalization;
using System.Text.RegularExpressions;
using Otomasyon.Desktop.Pages;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>The colours stand twice, in the theme and in the style sheet, because neither can read the other; and everything written in them must be readable.</summary>
public sealed class DesktopThemeTests
{
    private const string White = "#FFFFFF";

    private static readonly IReadOnlyDictionary<string, string> Sheet = Regex.Matches(PageStage.File("css/desktop.css"), "--desk-([a-z-]+): (#[0-9A-F]{6});")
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

    [Fact]
    public void The_edge_of_a_field_can_be_seen()
    {
        Assert.InRange(Contrast(DesktopTheme.Edge, White), 3, 21);
        Assert.InRange(Contrast(DesktopTheme.Edge, DesktopTheme.Page), 3, 21);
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
