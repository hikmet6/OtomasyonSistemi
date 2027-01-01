using System.Globalization;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Scanning;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Layout;

/// <summary>
/// Where the top bar's search goes on Enter (issue 16b, K6 a), and the screens it suggests while typing. Pure. Screen
/// titles are compared the Turkish way (<c>tr-TR</c>, any case: "ızgara" finds "Izgara", "iş" finds "İş") whatever the
/// culture the code runs in; a shelf label is upper-cased the invariant way by <see cref="BinLabel"/>, so "izmir" never
/// becomes "İZMİR".
/// </summary>
public static class SearchRoute
{
    /// <summary>The longest text the search takes (as Ürün Ara's box).</summary>
    public const int MaxLength = 100;

    /// <summary>The most screen titles suggested.</summary>
    public const int MaxSuggestions = 5;

    private static readonly CompareInfo Turkish = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;

    /// <summary>
    /// The address for the text: (1) a shelf label opens Raf Sorgula at it; (2) a screen title typed in full opens that
    /// screen; (3) anything else opens Ürün Ara with <c>ac=1</c>, which opens the detail of a single card. Null for an empty
    /// box, and where the user may not go: a label without Raf Sorgula (see <see cref="Refusal"/>), no product search without
    /// Ürün Ara.
    /// </summary>
    public static string? For(string? text, IEnumerable<ScreenEntry> screens, bool canSearchProducts = true, bool canQueryBins = true)
    {
        var typed = Clip(text);
        if (typed.Length == 0)
        {
            return null;
        }

        if (BinLabel.TryParse(typed, out var branchCode, out var binCode))
        {
            return canQueryBins ? SearchNames.BinQueryUrl(BinLabel.Format(branchCode, binCode)) : null;
        }

        if (screens.FirstOrDefault(entry => Turkish.Compare(entry.Title, typed, CompareOptions.IgnoreCase) == 0) is { } screen)
        {
            return screen.Route;
        }

        return canSearchProducts ? ProductUrl(typed) : null;
    }

    /// <summary>
    /// What the box says when Enter leads nowhere: a shelf label without Raf Sorgula gets Tara's refusal
    /// (<see cref="ScanTexts.NoPermission"/>, review 16b M4); anything else stays quiet.
    /// </summary>
    public static string? Refusal(string? text, bool canQueryBins) =>
        !canQueryBins && BinLabel.TryParse(Clip(text), out _, out _) ? ScanTexts.NoPermission : null;

    /// <summary>
    /// The lines of the drop-down list, in order: the screens, the cards, then "Ürün Ara'da ara" (with the product view and
    /// at least two letters), or for a shelf label "Raf Sorgula: B:…" (with Raf Sorgula). Empty for an empty box.
    /// </summary>
    public static List<SearchOption> Options(
        string? text, IEnumerable<ScreenEntry> screens, IEnumerable<SearchCard> cards, bool canSearchProducts, bool canQueryBins = true)
    {
        var typed = Clip(text);
        if (typed.Length == 0)
        {
            return [];
        }

        List<SearchOption> options =
        [
            .. screens.Select(s => new SearchOption(SearchOptionKind.Screen, s.Route, s.Icon, s.Title, null)),
            .. cards.Select(c => new SearchOption(SearchOptionKind.Card, ProductUrl(c.InternalCode), Icons.Material.Filled.Inventory2,
                c.Designation, $"{c.InternalCode} · {c.BrandName}")),
        ];
        if (BinLabel.TryParse(typed, out var branchCode, out var binCode))
        {
            // A shelf label is no product search: Raf Sorgula for whoever may open it, nothing for anyone else (fix round M-3).
            if (canQueryBins)
            {
                var label = BinLabel.Format(branchCode, binCode);
                options.Add(new SearchOption(SearchOptionKind.Bin, SearchNames.BinQueryUrl(label), Icons.Material.Filled.QrCodeScanner, $"Raf Sorgula: {label}", null));
            }
        }
        else if (canSearchProducts && typed.Length >= 2)
        {
            options.Add(new SearchOption(SearchOptionKind.Search, ProductUrl(typed), Icons.Material.Filled.Search, $"Ürün Ara'da ara: “{typed}”", null));
        }

        return options;
    }

    /// <summary>The marked line after ↓ or ↑: round the list; -1 for an empty list.</summary>
    public static int MoveActive(int active, int count, bool down)
    {
        if (count == 0)
        {
            return -1;
        }

        if (active < 0 || active >= count)
        {
            return down ? 0 : count - 1;
        }

        return ((down ? active + 1 : active - 1) + count) % count;
    }

    /// <summary>Ürün Ara at the text, opening the detail of a single card.</summary>
    public static string ProductUrl(string text) => SearchNames.SearchUrl(text) + "&ac=1";

    /// <summary>Up to five screens whose title contains the text, in catalog order.</summary>
    public static IReadOnlyList<ScreenEntry> Suggest(string? text, IEnumerable<ScreenEntry> screens) => [.. Matching(text, screens).Take(MaxSuggestions)];

    /// <summary>Every screen whose title contains the text, in the order given; none for an empty text. The desktop app filters its menu by it.</summary>
    public static IEnumerable<ScreenEntry> Matching(string? text, IEnumerable<ScreenEntry> screens)
    {
        var typed = Clip(text);
        return typed.Length == 0 ? [] : screens.Where(entry => Turkish.IndexOf(entry.Title, typed, CompareOptions.IgnoreCase) >= 0);
    }

    private static string Clip(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length > MaxLength ? trimmed[..MaxLength] : trimmed;
    }
}

/// <summary>Texts of the top bar.</summary>
public static class ShellTexts
{
    /// <summary>The user menu's device line (K2): "Cihaz: Tezgâh · Telefon"; null when the browser is no approved device.</summary>
    public static string? DeviceLine(CurrentDeviceResponse? device) =>
        device is { DeviceId: not null, Name: { Length: > 0 } name } && ChannelNames.Of(device.Kind) is { Length: > 0 } channel
            ? $"Cihaz: {name} · {channel}"
            : null;
}

/// <summary>What a line of the top bar's drop-down list is.</summary>
public enum SearchOptionKind
{
    Screen,
    Card,
    Search,
    Bin,
}

/// <summary>A line of the top bar's drop-down list: where it goes and what it shows.</summary>
public sealed record SearchOption(SearchOptionKind Kind, string Route, string Icon, string Title, string? Detail);
