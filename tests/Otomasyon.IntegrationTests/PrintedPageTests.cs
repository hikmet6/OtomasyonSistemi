using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using Otomasyon.Web.Ui.Layout;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, A-5: only the document reaches the paper. A notification still on screen (a slip printed right after "Araç çıktı")
/// was printed on it, because the print style named a class the control library does not have.
/// </summary>
public sealed partial class PrintedPageTests
{
    [Fact]
    public async Task A_notification_on_screen_stays_off_the_paper()
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<PrintLayout>(new() { ["Body"] = (RenderFragment)(b => b.AddContent(0, "Sevk fişi")) });
        await screen.RunAsync(() =>
        {
            screen.Service<ISnackbar>().Add("Araç çıktı yazıldı.");
            return Task.CompletedTask;
        });
        var html = await screen.HtmlAsync(root);
        Assert.Contains("Araç çıktı yazıldı.", html, StringComparison.Ordinal);

        var paper = OnPaper(html);

        Assert.Contains("Sevk fişi", paper, StringComparison.Ordinal);
        Assert.DoesNotContain("Araç çıktı yazıldı.", paper, StringComparison.Ordinal);
        Assert.DoesNotContain("mud-snackbar", Style().Replace(paper, string.Empty), StringComparison.Ordinal);
    }

    /// <summary>A page of the app itself that prints (the shelving list): the bars, the menu and what the library draws over the page are marked as well.</summary>
    [Fact]
    public void The_frame_of_the_app_stays_off_the_paper()
    {
        var layout = File.ReadAllText(Path.Combine(RepoFiles.WebUi, "Layout", "MainLayout.razor"));
        var bottom = File.ReadAllText(Path.Combine(RepoFiles.WebUi, "Layout", "BottomBar.razor"));

        var hidden = layout[layout.IndexOf("<div class=\"no-print\">", StringComparison.Ordinal)..layout.IndexOf("</div>", StringComparison.Ordinal)];
        Assert.All(["<MudPopoverProvider", "<MudDialogProvider", "<MudSnackbarProvider"], provider => Assert.Contains(provider, hidden, StringComparison.Ordinal));
        Assert.Matches("<MudAppBar [^>]*Class=\"no-print\"", layout);
        Assert.Matches("<MudDrawer [^>]*Class=\"no-print\"", layout);
        Assert.Contains("Class=\"bottom-bar no-print\"", bottom, StringComparison.Ordinal);
    }

    /// <summary>One rule hides all of it, on every page; a page that names the library's own classes would name them wrong again.</summary>
    [Fact]
    public void One_rule_keeps_it_off_the_paper()
    {
        var css = File.ReadAllText(Path.Combine(RepoFiles.WebRoot, "css", "app.css"));

        Assert.Matches(@"@media print \{\s*\.no-print, #blazor-error-ui \{\s*display: none !important;", css);
        Assert.Empty(RepoFiles.UiPages().Where(f => MudInPrint().IsMatch(File.ReadAllText(f))).Select(Path.GetFileName));
    }

    /// <summary>A-6: the bar above a sheet is touched on a phone as well.</summary>
    [Theory]
    [InlineData("Layout/A4Page.razor")]
    [InlineData("Pages/Bins/LabelPrintPage.razor")]
    public void Every_button_of_the_bar_above_a_sheet_is_high_enough_for_a_finger(string page)
    {
        var buttons = Button().Matches(File.ReadAllText(Path.Combine(RepoFiles.WebUi, page))).Select(m => m.Value).ToList();

        Assert.Equal(2, buttons.Count);
        Assert.All(buttons, b => Assert.Contains("Class=\"touch-target\"", b, StringComparison.Ordinal));
    }

    /// <summary>What is left of a drawn page when everything marked <c>no-print</c> is taken out, with all it holds.</summary>
    internal static string OnPaper(string html)
    {
        while (Marked().Match(html) is { Success: true } open)
        {
            var (at, depth) = (open.Index + open.Length, 1);
            while (depth > 0 && Div().Match(html, at) is { Success: true } next)
            {
                (at, depth) = (next.Index + next.Length, depth + (next.Value.StartsWith("</", StringComparison.Ordinal) ? -1 : 1));
            }

            html = html[..open.Index] + html[at..];
        }

        return html;
    }

    [GeneratedRegex("<div [^>]*class=\"[^\"]*\\bno-print\\b[^\"]*\"[^>]*>")]
    private static partial Regex Marked();

    [GeneratedRegex("</div>|<div\\b[^>]*>")]
    private static partial Regex Div();

    [GeneratedRegex("<style.*?</style>", RegexOptions.Singleline)]
    private static partial Regex Style();

    [GeneratedRegex(@"\.mud-(snackbar|appbar|drawer|dialog|popover)[^\n]*display: none")]
    private static partial Regex MudInPrint();

    [GeneratedRegex("<MudButton.*?</MudButton>", RegexOptions.Singleline)]
    private static partial Regex Button();
}
