using Microsoft.Web.WebView2.Core;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The right mouse button: people paste with it, so the browser's own menu stays, with its own words and its own way to the clipboard. What belongs to
/// a browser and not to a program (print, save, search the web, inspect) is taken out.
/// </summary>
internal static class PageMenu
{
    private static readonly string[] Kept = ["undo", "redo", "cut", "copy", "paste", "selectAll"];

    public static void CutDown(CoreWebView2ContextMenuRequestedEventArgs menu)
    {
        for (var at = menu.MenuItems.Count - 1; at >= 0; at--)
        {
            if (!Kept.Contains(menu.MenuItems[at].Name, StringComparer.Ordinal))
            {
                menu.MenuItems.RemoveAt(at);
            }
        }

        // "Handled" and nothing chosen: no menu opens.
        menu.Handled = menu.MenuItems.Count == 0 || !(menu.ContextMenuTarget.IsEditable || menu.ContextMenuTarget.HasSelection);
    }
}
