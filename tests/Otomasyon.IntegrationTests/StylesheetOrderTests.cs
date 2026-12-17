using System.Text.RegularExpressions;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The app's stylesheet comes after MudBlazor's (review 16b fix round I-1, M-1, M-2): a rule of <c>css/app.css</c> on a
/// class put on a MudBlazor component (<c>.phone-fab</c> on a MudFab, <c>.app-content</c> on a MudContainer) then wins
/// over MudBlazor's own rule of the same weight instead of silently losing to it. Reads index.html as text; the result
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

    [GeneratedRegex("<link[^>]*rel=\"stylesheet\"[^>]*href=\"(?<href>[^\"]+)\"")]
    private static partial Regex Stylesheet();
}
