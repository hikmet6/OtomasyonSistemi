using System.Text.RegularExpressions;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The app's stylesheet comes after MudBlazor's (review 16b fix round I-1, M-1, M-2): a rule of <c>css/app.css</c> on a
/// class put on a MudBlazor component (<c>.phone-fab</c> on a MudFab, <c>.app-content</c> on a MudContainer) then wins
/// over MudBlazor's own rule of the same weight instead of silently losing to it; and Liste / Ayrıntılı Liste keeps its
/// group from repainting the chosen button. Reads index.html and the markup as text; the result
/// on screen is checked in the browser.
/// </summary>
public sealed partial class StylesheetOrderTests
{
    [Fact]
    public void App_css_is_loaded_after_mudblazor_css()
    {
        var html = Regex.Replace(File.ReadAllText(Path.Combine(RepoFiles.WebRoot, "index.html")), "<!--.*?-->", string.Empty, RegexOptions.Singleline);
        var sheets = Stylesheet().Matches(html).Select(m => m.Groups["href"].Value).ToList();

        var mud = sheets.IndexOf("_content/MudBlazor/MudBlazor.min.css");
        var app = sheets.IndexOf("css/app.css");
        Assert.True(mud >= 0, "index.html does not load MudBlazor.min.css.");
        Assert.True(app > mud, "css/app.css must come after MudBlazor.min.css, or its rules lose to MudBlazor's of the same weight.");
    }

    [Fact]
    public void The_list_mode_switch_lets_the_chosen_button_show_its_own_fill()
    {
        // MudButtonGroup's default OverrideStyles paints every button with the group's background, which hid the filled
        // one (browser re-check B-2). Pins the markup only; the colour itself is checked in the browser.
        var markup = File.ReadAllText(Path.Combine(RepoFiles.WebUi, "Reports", "ListModeSwitch.razor"));

        Assert.Contains("<MudButtonGroup", markup, StringComparison.Ordinal);
        Assert.Contains("OverrideStyles=\"false\"", markup, StringComparison.Ordinal);
    }

    [GeneratedRegex("<link[^>]*rel=\"stylesheet\"[^>]*href=\"(?<href>[^\"]+)\"")]
    private static partial Regex Stylesheet();
}
