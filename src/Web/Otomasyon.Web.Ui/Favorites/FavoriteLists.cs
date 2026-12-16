using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Web.Ui.Favorites;

/// <summary>The screens of the two favorite panels of the home page.</summary>
public sealed record FavoritePanels(IReadOnlyList<ScreenEntry> Screens, IReadOnlyList<ScreenEntry> Reports);

/// <summary>
/// Turns the stored favorites into what the panels show (issue 16b, K4). Pure: a key the catalog no longer has and a
/// screen the user can no longer see (a permission taken away, another channel) are left out but stay on the server, so
/// they come back with the permission.
/// </summary>
public static class FavoriteLists
{
    /// <summary>The panel a tile's star writes to: a report to Favori Raporlar, any other screen to Favori Ekranlar.</summary>
    public static FavoriteKind KindOf(ScreenEntry entry) => entry.Kind == ScreenKind.Report ? FavoriteKind.Report : FavoriteKind.Screen;

    /// <summary>
    /// Each panel's entries in the order added, each once. A favorite stored under the other kind than its entry's (the
    /// catalog moved a screen between screens and reports) is left out, as its tile's star shows it empty.
    /// </summary>
    public static FavoritePanels Resolve(IEnumerable<FavoriteItem> favorites, IReadOnlyList<ScreenEntry> catalog, Func<string, bool> has)
    {
        var byKey = catalog.ToDictionary(entry => entry.Key, StringComparer.Ordinal);
        var shown = favorites
            .Select(favorite => byKey.TryGetValue(favorite.Key, out var entry) && KindOf(entry) == favorite.Kind ? entry : null)
            .OfType<ScreenEntry>()
            .Where(entry => entry.Visible(has))
            .Distinct()
            .ToList();
        return new FavoritePanels(
            [.. shown.Where(entry => entry.Kind != ScreenKind.Report)],
            [.. shown.Where(entry => entry.Kind == ScreenKind.Report)]);
    }
}
