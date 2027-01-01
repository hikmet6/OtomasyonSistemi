using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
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
    /// </summary>
    private const string ThreePictures =
        """{"expression":"new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(done))))","awaitPromise":true}""";

    public PageControl()
    {
        // What stands there until the page is drawn.
        DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(DesktopTheme.Page);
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
