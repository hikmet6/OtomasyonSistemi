using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using Otomasyon.Desktop.Pages;

namespace Otomasyon.Desktop.Tabs;

/// <summary>The WebView2 control, which is a window of its own, with what a tab opened behind needs: a picture that is right the moment it is shown.</summary>
internal sealed class PageControl : WebView2
{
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
}
