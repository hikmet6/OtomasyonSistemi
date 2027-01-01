using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>A PDF in the browser's own viewer: from memory, of any size, and with nothing that leads out of it past the program.</summary>
[Collection(TabStage.Collection)]
public sealed class DocumentViewTests
{
    [Fact(Explicit = true)]
    public Task A_file_is_shown_from_memory_whatever_its_name_and_size_and_again_when_it_broke() => TabStage.RunAsync(async stage =>
    {
        var tab = Tab(SamplePdf.Make(sheets: 3, ballast: 5_000_000), "Teklif %20 #1 ?şğİı+&.pdf");
        var view = stage.Open(tab);
        await ShownAsync(view);
        Assert.Equal("\"application/pdf\"", await Web(view).ExecuteScriptAsync("document.contentType"));
        Assert.True(view.Print.IsEnabled);

        TabStage.Kill(await RendererAsync(view));
        await TabStage.UntilAsync(() => view.Problem == TabProblem.ProcessEnded, "the end of its process");
        Assert.False(view.Print.IsEnabled);
        await view.ReloadAsync();
        await ShownAsync(view);
        Assert.Null(view.Problem);

        // And a second time beside it, as when somebody presses "PDF aç" again.
        view.Visibility = Visibility.Collapsed;
        Assert.Equal(CoreWebView2MemoryUsageTargetLevel.Low, Web(view).MemoryUsageTargetLevel);
        await ShownAsync(stage.Open(tab));
    });

    [Fact(Explicit = true)]
    public Task A_link_goes_to_the_computers_own_program_and_never_to_a_screen() => TabStage.RunAsync(async stage =>
    {
        var view = stage.Open(Tab(SamplePdf.Make(upper: "https://ornek.com/urun?a=1", lower: "https://0.0.0.1/stok-durumu")));
        await ShownAsync(view);

        // The viewer paints the sheet before it knows the links of it: pressed until it does.
        await TabStage.UntilAsync(
            async () =>
            {
                await PressAsync(view, 0.35);
                await Task.Delay(200);
                return stage.Outside.Count > 0;
            },
            "the link");
        await PressAsync(view, 0.75);
        await Task.Delay(300);

        Assert.All(stage.Outside, address => Assert.Equal("https://ornek.com/urun?a=1", address));
        Assert.Null(view.Problem);
        await ShownAsync(view);
    });

    /// <summary>The person closes it, and the bytes go: in the program at once, and on the disk they never were.</summary>
    [Fact(Explicit = true)]
    public Task Nothing_is_left_of_a_file_that_was_closed() => TabStage.RunAsync(async stage =>
    {
        // In two halves, so this very test does not stand in the folder as a whole.
        var mark = "iz-" + Guid.NewGuid().ToString("N");
        List<string> found = [];
        using var temp = new FileSystemWatcher(Path.GetTempPath()) { IncludeSubdirectories = true, EnableRaisingEvents = true };
        temp.Created += (_, file) => found.Add(file.FullPath);

        var (bytes, browser) = await ShowAndCloseAsync(stage, mark);
        await TabStage.EndedAsync(browser);
        temp.EnableRaisingEvents = false;

        for (var turn = 0; turn < 20 && bytes.IsAlive; turn++)
        {
            await Task.Delay(50);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(bytes.IsAlive, "The bytes of the file are still held.");
        var files = Directory.EnumerateFiles(stage.Folder, "*", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(files);
        Assert.DoesNotContain(files, file => Holds(File.ReadAllBytes(file), "%PDF-1.7") || Holds(File.ReadAllBytes(file), mark));
        Assert.DoesNotContain(files.Concat(found), file => file.Contains(mark, StringComparison.Ordinal) || file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
    });

    [Fact(Explicit = true)]
    public Task Closed_while_it_starts_it_leaves_nothing_behind() => TabStage.RunAsync(async stage =>
    {
        var tab = Tab(SamplePdf.Make());
        foreach (var wait in (int[])[0, 1, 20, 60, 120, 250, 500])
        {
            var view = stage.Open(tab);
            await Task.Delay(wait);
            await stage.CloseAsync(view);
            Assert.Null(view.Problem);
        }

        await ShownAsync(stage.Open(tab));
        Assert.Empty(stage.Log);
    });

    /// <summary>A page is not to write a file past the program either.</summary>
    [Fact(Explicit = true)]
    public Task No_page_downloads_by_itself() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());
        bool? refused = null;
        TabStage.Web(view).DownloadStarting += (_, download) => refused = download is { Cancel: true, Handled: true };

        await TabStage.JsAsync(view, """
            const link = document.createElement('a');
            link.href = URL.createObjectURL(new Blob(['gizli']));
            link.download = 'kendiliginden.txt';
            link.click();
            """);
        await TabStage.UntilAsync(() => refused is not null, "the download");

        Assert.True(refused);
    });

    private static WorkspaceTab Tab(byte[] content, string name = "teklif.pdf") =>
        new WorkspaceTabs(new Here(), NullLogger<WorkspaceTabs>.Instance).OpenDocument(new ExcelFile(name, content))!;

    private static CoreWebView2 Web(DocumentView view) => ((WebView2)view.Page.Child).CoreWebView2;

    /// <summary>In a method of its own, so that no variable of the test holds the bytes.</summary>
    private static async Task<(WeakReference Bytes, int Browser)> ShowAndCloseAsync(TabStage stage, string mark)
    {
        var content = SamplePdf.Make(sheets: 3, ballast: 2_000_000).Concat(Encoding.ASCII.GetBytes($"%{mark}\n")).ToArray();
        var tabs = new WorkspaceTabs(new Here(), NullLogger<WorkspaceTabs>.Instance);
        var tab = tabs.OpenDocument(new ExcelFile(mark + ".pdf", content))!;
        var view = stage.Open(tab);
        await ShownAsync(view);
        var browser = (int)Web(view).BrowserProcessId;
        await tabs.CloseAsync(tab);
        await stage.CloseAsync(view);
        return (new WeakReference(content), browser);
    }

    /// <summary>Waits until the colour of the first sheet fills a good part of the picture.</summary>
    private static async Task ShownAsync(DocumentView view)
    {
        await TabStage.UntilAsync(() => !view.IsStarting, "the file");
        await TabStage.UntilAsync(async () => view.Problem is null && await ShareAsync(view) > 0.1, "the picture of the first sheet");
    }

    private static async Task<double> ShareAsync(DocumentView view)
    {
        using var file = new MemoryStream();
        await Web(view).CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        file.Position = 0;
        var picture = new FormatConvertedBitmap(BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgr32, null, 0);
        var points = new uint[picture.PixelWidth * picture.PixelHeight];
        picture.CopyPixels(points, picture.PixelWidth * 4, 0);
        var wanted = (uint)((SamplePdf.First.R << 16) | (SamplePdf.First.G << 8) | SamplePdf.First.B);
        return points.Count(point => (point & 0xFFFFFF) == wanted) / (double)points.Length;
    }

    /// <summary>Presses the middle of the view, this far down.</summary>
    private static async Task PressAsync(DocumentView view, double down)
    {
        var (x, y) = (view.Page.ActualWidth / 2, view.Page.ActualHeight * down);
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
        {
            await Web(view).CallDevToolsProtocolMethodAsync(
                "Input.dispatchMouseEvent", System.Text.Json.JsonSerializer.Serialize(new { type, x, y, button = "left", clickCount = 1 }));
        }
    }

    private static async Task<int> RendererAsync(DocumentView view)
    {
        var made = Web(view).Environment;
        var processes = await made.GetProcessExtendedInfosAsync();
        return processes.First(each => each.AssociatedFrameInfos.Any(frame => frame.FrameKind == CoreWebView2FrameKind.MainFrame && frame.Source == Web(view).Source))
            .ProcessInfo.ProcessId;
    }

    private static bool Holds(byte[] file, string mark) =>
        file.AsSpan().IndexOf(Encoding.UTF8.GetBytes(mark)) >= 0 || file.AsSpan().IndexOf(Encoding.Unicode.GetBytes(mark)) >= 0;

    private sealed class Here : IUiThread
    {
        public bool IsCurrent => true;

        public void Post(Action action) => System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(action);
    }
}
