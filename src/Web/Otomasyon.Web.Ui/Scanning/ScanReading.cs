using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Scanning;

/// <summary>What a reading is: nothing, a shelf label, a malformed label, a refused code, or a code for the catalog.</summary>
public enum ScanKind
{
    Empty,
    Bin,
    Unreadable,
    Invalid,
    Resolve,
}

/// <summary>A reading sorted by <see cref="ScanReading.Classify"/>: its cleaned text, and where it goes or why not.</summary>
public sealed record ScanClass(ScanKind Kind, string Text, string? Route, string? Message);

/// <summary>Where a resolved code goes, or what to say in the dialog (which stays open then).</summary>
public sealed record ScanOutcome(string? Route, string? Message, bool CanRetry);

/// <summary>
/// What Tara does with a reading (issue 16b, K8). Pure. Surrounding blanks and the reader's CR/LF are dropped; a label is
/// read by <see cref="BinLabel"/> (any case, invariant capitals: no dotted İ in a Turkish culture).
/// </summary>
public static class ScanReading
{
    /// <summary>The longest code taken, as Ürün Ara's box.</summary>
    public const int MaxLength = 100;

    /// <summary>Sorts a reading: a label opens Raf Sorgula, a malformed label (<c>B:MAGAZA</c>) and a code over 100
    /// characters or holding control or invisible format characters (a GS1 separator, a zero-width space, a direction
    /// mark: review 16b N3) are refused, anything else is resolved.</summary>
    public static ScanClass Classify(string? read)
    {
        var text = read?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return new ScanClass(ScanKind.Empty, text, null, null);
        }

        if (text.Length > MaxLength || text.Any(IsHidden))
        {
            return new ScanClass(ScanKind.Invalid, text, null, ScanTexts.InvalidCode);
        }

        if (BinLabel.TryParse(text, out var branchCode, out var binCode))
        {
            return new ScanClass(ScanKind.Bin, BinLabel.Format(branchCode, binCode), SearchNames.BinQueryUrl(BinLabel.Format(branchCode, binCode)), null);
        }

        return text.StartsWith(BinLabel.Prefix, StringComparison.OrdinalIgnoreCase)
            ? new ScanClass(ScanKind.Unreadable, text, null, BinInput.UnreadableLabel)
            : new ScanClass(ScanKind.Resolve, text, null, null);
    }

    private static bool IsHidden(char c) => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format;

    /// <summary>The catalog's answer for a code: one card opens its detail on Ürün Ara, several the list there; nothing
    /// found and a failed call keep the dialog open (a failed call can be retried).</summary>
    public static ScanOutcome AfterResolve(ApiResult<SearchResolveResult> result, string read)
    {
        if (!result.Succeeded)
        {
            return new ScanOutcome(null, result.ErrorText, CanRetry: true);
        }

        var answer = result.Value!;
        return answer.Kind switch
        {
            SearchResolveKind.Product => new ScanOutcome(SearchRoute.ProductUrl(read), null, false),
            SearchResolveKind.Products => new ScanOutcome(SearchNames.SearchUrl(read), null, false),
            SearchResolveKind.Bin when answer.BranchCode is { } branch && answer.BinCode is { } bin =>
                new ScanOutcome(SearchNames.BinQueryUrl(BinLabel.Format(branch, bin)), null, false),
            _ => new ScanOutcome(null, ScanTexts.NotFound(read), false),
        };
    }

    /// <summary>The general mode's refusal: a label needs Raf Sorgula, a code Ürün Ara; null when the user may go on.</summary>
    public static string? Refusal(ScanClass reading, Func<string, bool> has) => reading.Kind switch
    {
        ScanKind.Bin when !ScreenCatalog.CanQueryBins(has) => ScanTexts.NoPermission,
        ScanKind.Resolve when !has(CatalogPermissions.ProductsView) => ScanTexts.NoPermission,
        _ => null,
    };

    /// <summary>Tara is offered to a user who may query a shelf or search products.</summary>
    public static bool CanScan(Func<string, bool> has) =>
        ScreenCatalog.CanQueryBins(has) || has(CatalogPermissions.ProductsView);
}

/// <summary>
/// Drops the same code read again within two seconds (the camera sees a label in many frames). A repeat does not extend
/// the window: a label held in front of the camera is taken again every two seconds.
/// </summary>
public sealed class ScanRepeats
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(2);

    private string? last;
    private DateTimeOffset lastAt;

    public bool IsRepeat(string text, DateTimeOffset now)
    {
        if (text == last && now - lastAt < Window)
        {
            return true;
        }

        last = text;
        lastAt = now;
        return false;
    }
}
