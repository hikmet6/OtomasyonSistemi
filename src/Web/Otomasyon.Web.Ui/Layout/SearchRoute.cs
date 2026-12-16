using System.Globalization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;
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
    /// box, and where the user may not go: no label without Raf Sorgula, no product search without Ürün Ara.
    /// </summary>
    public static string? For(string? text, IEnumerable<ScreenEntry> screens, bool canSearchProducts = true, bool canQueryBins = true)
    {
        var typed = Clip(text);
        if (typed.Length == 0)
        {
            return null;
        }

        if (canQueryBins && BinLabel.TryParse(typed, out var branchCode, out var binCode))
        {
            return SearchNames.BinQueryUrl(BinLabel.Format(branchCode, binCode));
        }

        if (screens.FirstOrDefault(entry => Turkish.Compare(entry.Title, typed, CompareOptions.IgnoreCase) == 0) is { } screen)
        {
            return screen.Route;
        }

        return canSearchProducts ? ProductUrl(typed) : null;
    }

    /// <summary>Ürün Ara at the text, opening the detail of a single card.</summary>
    public static string ProductUrl(string text) => SearchNames.SearchUrl(text) + "&ac=1";

    /// <summary>Up to five screens whose title contains the text, in catalog order.</summary>
    public static IReadOnlyList<ScreenEntry> Suggest(string? text, IEnumerable<ScreenEntry> screens)
    {
        var typed = Clip(text);
        return typed.Length == 0
            ? []
            : [.. screens.Where(entry => Turkish.IndexOf(entry.Title, typed, CompareOptions.IgnoreCase) >= 0).Take(MaxSuggestions)];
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
