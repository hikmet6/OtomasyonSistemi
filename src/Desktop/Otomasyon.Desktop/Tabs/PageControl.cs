using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Otomasyon.Desktop.Pages;

namespace Otomasyon.Desktop.Tabs;

/// <summary>The WebView2 control, which is a window of its own, with what a tab opened behind needs: a picture that is right the moment it is shown.</summary>
internal sealed partial class PageControl : WebView2
{
    private const uint OnlyTheOrder = 0x0013;

    /// <summary>
    /// Three turns of the page's own drawing. The browser begins with a picture while the one before is still on its way to the screen: only the third says
    /// that the first has arrived. After two, one change of 27 still showed a page half drawn; after three, none.
    /// The very first picture of a page that was opened behind takes longer than that: in 27 of 40 first showings it came up to 26 ms after the third turn, and in 4
    /// the bare ground was seen. The browser says itself when it is on the screen ("first-contentful-paint"), so there the page waits for that.
    /// </summary>
    private static readonly string ThreePictures = JsonSerializer.Serialize(new
    {
        expression = """
            new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(() => {
                if (performance.getEntriesByName('first-contentful-paint').length) return done();
                new PerformanceObserver((_, watch) => { watch.disconnect(); requestAnimationFrame(done); }).observe({ type: 'paint', buffered: true });
            }))))
            """,
        awaitPromise = true,
    });

    private bool shown;
    private bool starting;

    public PageControl()
    {
        // What stands there until the page is drawn.
        DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(DesktopTheme.Page);
    }

    /// <summary>Starts the browser's part of it. Ends also when it is disposed meanwhile.</summary>
    public async Task StartAsync(CoreWebView2Environment made, CancellationToken closing)
    {
        var options = made.CreateCoreWebView2ControllerOptions();
        // Nothing of a page or a file is written to the disk, and nothing of it is left when the program ends.
        options.IsInPrivateModeEnabled = true;
        starting = true;
        try
        {
            await EnsureCoreWebView2Async(made, options);
        }
        catch (Exception) when (closing.IsCancellationRequested)
        {
            // Disposed while it started, it gives up its start with one exception or another.
        }

        starting = false;
        if (!closing.IsCancellationRequested)
        {
            Show(shown);
        }
    }

    /// <summary>
    /// Shows or hides it; nothing else may set its visibility. While it starts it looks at its own and at nobody's above it, or the page of a hidden tab would
    /// believe that it is seen. And it reads that once and follows it only a step later: what came between would be lost, and a page that is seen would stand there
    /// empty. So it waits for the end of the start.
    /// </summary>
    public void Show(bool visible)
    {
        shown = visible;
        if (!starting)
        {
            Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Gives a hidden control its size. WPF does so only when it is shown, and for a tenth of a second the page stood there as small as it was made, with
    /// black beside it.
    /// </summary>
    public void SizeHidden(Size room)
    {
        var scale = VisualTreeHelper.GetDpi(this);
        OnWindowPositionChanged(new Rect(0, 0, room.Width * scale.DpiScaleX, room.Height * scale.DpiScaleY));
    }

    /// <summary>Of several that stand in the same place one sees the uppermost. It takes neither the keyboard nor another size.</summary>
    public void StandOver()
    {
        if (Handle != 0)
        {
            SetWindowPos(Handle, 0, 0, 0, 0, 0, OnlyTheOrder);
        }
    }

    /// <summary>See <see cref="TabView.SeenAsync"/>. A page that is hidden has no turn to draw, so this waits until it is shown.</summary>
    public async Task SeenAsync()
    {
        try
        {
            if (CoreWebView2 is { } web)
            {
                await web.CallDevToolsProtocolMethodAsync("Runtime.evaluate", ThreePictures);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException)
        {
            // It ended: there is nothing to wait for.
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int left, int top, int width, int height, uint flags);
}
