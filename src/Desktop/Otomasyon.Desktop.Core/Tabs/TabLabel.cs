using MudBlazor;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Core.Tabs;

/// <summary>What stands on a tab: its name and its icon.</summary>
internal static class TabLabel
{
    /// <summary>The title of the web's own home view and of the page around every other one, which says nothing in a row of tabs.</summary>
    private const string Program = "Otomasyon";

    /// <summary>The host the pages have in the web view, which gives the address as the title of a page without one.</summary>
    private const string PageHost = "0.0.0.1";

    public static string Title(string? pageTitle, string address)
    {
        if (!string.IsNullOrWhiteSpace(pageTitle) && pageTitle != Program && !pageTitle.StartsWith(PageHost, StringComparison.Ordinal))
        {
            return pageTitle;
        }

        return IsHome(address) ? DesktopTexts.Home : ScreenAt(address)?.Title ?? DesktopTexts.SomePage;
    }

    /// <summary>An SVG drawing, as <see cref="ScreenEntry.Icon"/>.</summary>
    public static string Icon(string address) =>
        IsHome(address) ? Icons.Material.Filled.Home : ScreenAt(address)?.Icon ?? Icons.Material.Filled.InsertDriveFile;

    private static bool IsHome(string address) => TabAddress.PathOf(address) == TabAddress.Home;

    /// <summary>The screen a page belongs to: a page under a screen's route has none of its own in the menu.</summary>
    private static ScreenEntry? ScreenAt(string address)
    {
        var path = TabAddress.PathOf(address) + "/";
        return ScreenCatalog.All.Where(screen => path.StartsWith(screen.Route + "/", StringComparison.Ordinal)).MaxBy(screen => screen.Route.Length);
    }
}
