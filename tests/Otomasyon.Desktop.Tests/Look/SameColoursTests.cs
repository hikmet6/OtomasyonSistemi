using System.Text.RegularExpressions;
using Otomasyon.Desktop.Pages;
using Otomasyon.Desktop.Tests.Pages;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>
/// The pages in the tabs and the windows around them are one program to the eye. What both have, they have in the same colour, although it has to be written
/// in three places: WPF, MudBlazor and a style sheet cannot read each other's.
/// </summary>
public sealed class SameColoursTests
{
    [Theory]
    [InlineData("NavyBrush", DesktopTheme.Navy)]
    [InlineData("AccentBrush", DesktopTheme.Accent)]
    [InlineData("PageBrush", DesktopTheme.Page)]
    [InlineData("LineBrush", DesktopTheme.Line)]
    [InlineData("EdgeBrush", DesktopTheme.Edge)]
    [InlineData("TextBrush", DesktopTheme.Text)]
    [InlineData("QuietTextBrush", DesktopTheme.QuietText)]
    [InlineData("FineBrush", DesktopTheme.Success)]
    [InlineData("WarningBrush", DesktopTheme.Warning)]
    [InlineData("ErrorBrush", DesktopTheme.Error)]
    public async Task The_theme_of_the_pages_has_the_colours_of_the_windows(string window, string page) => Assert.Equal(await OfTheWindowsAsync(window), page);

    /// <summary>Every colour the style sheet names, so that a new one is either the windows' too or said here to be the page's alone.</summary>
    [Fact]
    public async Task The_style_sheet_of_the_pages_has_them_too()
    {
        var sheet = Regex.Matches(PageStage.File("css/desktop.css"), "--desk-([a-z-]+): (#[0-9A-F]{6});").ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        var windows = new Dictionary<string, string>
        {
            ["navy"] = "NavyBrush", ["navy-light"] = "LighterNavyBrush", ["accent"] = "AccentBrush", ["panel-head"] = "PanelHeadBrush", ["page"] = "PageBrush",
            ["line"] = "LineBrush", ["text"] = "TextBrush", ["text-quiet"] = "QuietTextBrush", ["error"] = "ErrorBrush",
        };

        // The star of a favorite is in no window.
        Assert.Equal(windows.Keys.Append("star").Order(), sheet.Keys.Order());
        foreach (var (name, brush) in windows)
        {
            Assert.Equal((name, await OfTheWindowsAsync(brush)), (name, sheet[name]));
        }
    }

    /// <summary>The icon of a group in the menu tells where on the home view its screens stand.</summary>
    [Fact]
    public async Task Each_group_of_screens_has_one_colour_in_the_menu_and_on_the_home_view()
    {
        var sheet = Regex.Matches(PageStage.File("css/desktop.css"), """\[data-group="(\w+)"\] \{\s+--group: (#[0-9A-F]{6});""").ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        Assert.Equal(Enum.GetNames<ScreenGroup>().Order(), sheet.Keys.Order());
        foreach (var (group, colour) in sheet)
        {
            Assert.Equal((group, colour), (group, await OfTheWindowsAsync($"{group}Brush")));
        }
    }

    private static Task<string> OfTheWindowsAsync(string brush) => LookThread.RunAsync(() =>
    {
        var colour = Themed.Colour(brush);
        return $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
    });
}
