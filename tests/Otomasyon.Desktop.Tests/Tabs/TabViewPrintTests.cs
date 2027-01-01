using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>
/// "Yazdır" on a page opens the browser's own print window. It stands in a window of the web view, so it goes wherever the tab goes. Nothing is printed here: it
/// is only opened, and goes with its tab.
/// </summary>
[Collection(TabStage.Collection)]
public sealed class TabViewPrintTests
{
    private delegate bool EachWindow(nint window, nint data);

    [Fact(Explicit = true)]
    public Task The_print_window_is_hidden_and_closed_with_its_tab() => TabStage.RunAsync(async stage =>
    {
        var printing = await stage.OpenDrawnAsync(new StageFrame());
        var other = await stage.OpenDrawnAsync(new StageFrame("/gorevler"), Visibility.Collapsed);
        var place = ((PageControl)printing.Child!).Handle;
        Assert.Equal(1, Pages());

        // Not waited for: the call comes back when the print window is closed.
        await TabStage.JsAsync(printing, "void setTimeout(() => window.print())");
        await TabStage.UntilAsync(() => Pages() == 2, "the print window");
        Assert.Equal("2", await TabStage.JsAsync(other, "1 + 1"));

        // What a tab behind another is, and every tab of a locked workspace.
        printing.Visibility = Visibility.Collapsed;
        await TabStage.UntilAsync(() => Pages() == 0, "nothing of the tab to be seen");
        printing.Visibility = Visibility.Visible;
        await TabStage.UntilAsync(() => Pages() == 2, "the print window again");
        Assert.Null(printing.Problem);

        await stage.CloseAsync(printing).WaitAsync(TimeSpan.FromSeconds(3));
        await TabStage.UntilAsync(() => Pages() == 0, "the end of the print window");
        Assert.Equal("2", await TabStage.JsAsync(other, "1 + 1"));
        Assert.Empty(stage.Log);

        // The page is one, and the print window over it another.
        int Pages()
        {
            var seen = 0;
            EnumChildWindows(place, (window, _) =>
            {
                var name = new StringBuilder(64);
                GetClassName(window, name, name.Capacity);
                seen += IsWindowVisible(window) && name.ToString() == "Chrome_RenderWidgetHostHWND" ? 1 : 0;
                return true;
            }, 0);
            return seen;
        }
    });

    [Fact(Explicit = true)]
    public Task The_lines_of_the_browser_do_not_come_onto_the_paper() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());

        // Written out they take a font and some thousand bytes more.
        Assert.InRange(await SizeAsync(withLines: true) - await SizeAsync(withLines: false), -100, 100);

        async Task<long> SizeAsync(bool withLines)
        {
            var settings = TabStage.Web(view).Environment.CreatePrintSettings();
            settings.ShouldPrintHeaderAndFooter = withLines;
            await using var paper = await TabStage.Web(view).PrintToPdfStreamAsync(settings);
            using var bytes = new MemoryStream();
            await paper.CopyToAsync(bytes);
            return bytes.Length;
        }
    });

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint above, EachWindow each, nint data);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int length);
}
