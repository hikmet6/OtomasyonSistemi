using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>
/// The Inventory module's API as the screens use it. The web client implements it over HTTP; the future desktop app
/// supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface IInventoryClient
{
    Task<ApiResult<IReadOnlyList<BinBranchSummary>>> GetBinBranchesAsync();

    /// <summary>The areas and shelves of a location, the areas first, at most <see cref="BinLists.Bins"/>.</summary>
    Task<ApiResult<IReadOnlyList<BinInfo>>> GetBinsAsync(Guid branchId);

    /// <summary>The shelves the server finds by a part of their code, their state and their first letters: for a location whose list came full.</summary>
    Task<ApiResult<IReadOnlyList<BinInfo>>> SearchShelvesAsync(Guid branchId, string? query, bool? isActive, string? prefix);

    /// <summary>The bin a label (B:LOKASYON:RAF) names; a passive bin too. The failure says in Turkish what was wrong with the label.</summary>
    Task<ApiResult<BinInfo>> ResolveBinAsync(string label, CancellationToken cancellationToken = default);

    Task<ApiResult<BinInfo>> CreateBinAsync(Guid branchId, CreateBinRequest request);

    Task<ApiResult<BinInfo>> UpdateBinAsync(Guid id, UpdateBinRequest request);

    Task<ApiResult> DeleteBinAsync(Guid id);

    Task<ApiResult<BinBatchResult>> CreateBinsAsync(Guid branchId, BinBatchRequest request);

    Task<ApiResult<List<BinLabelInfo>>> GetLabelsAsync(BinLabelRequest request);

    Task<ApiResult<IReadOnlyList<StorageConditionInfo>>> GetStorageConditionsAsync();

    Task<ApiResult<StorageConditionInfo>> CreateStorageConditionAsync(SaveStorageConditionRequest request);

    Task<ApiResult<StorageConditionInfo>> UpdateStorageConditionAsync(Guid id, SaveStorageConditionRequest request);
}

/// <summary>Turkish names and small rules of bins and areas for the screens.</summary>
public static class BinNames
{
    public static string KindOf(BinKind kind) => kind switch
    {
        BinKind.Shelf => "Raf",
        BinKind.Incoming => "Gelenler",
        BinKind.Outgoing => "Gidecekler",
        BinKind.Reserved => "Ayrılanlar",
        BinKind.Damaged => "Hasarlı",
        BinKind.InTransit => "Yoldaki",
        _ => string.Empty,
    };

    /// <summary>A place as the screens name it by its code: "Gelenler" for GELENLER, a shelf's code as it is.</summary>
    public static string Place(string code) => BinAreas.Kinds.Where(k => BinAreas.CodeOf(k) == code).Select(KindOf).FirstOrDefault(code);

    /// <summary>The large text on a label: the code of a shelf, the area's Turkish name in Turkish capitals (GİDECEKLER).</summary>
    public static string LabelText(BinKind kind, string code) =>
        kind == BinKind.Shelf ? code : KindOf(kind).ToUpper(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));

    /// <summary>Whether a label can be printed for it: not the virtual Yoldaki, not a closed Ayrılanlar.</summary>
    public static bool IsPrintable(BinInfo bin) => bin.Kind != BinKind.InTransit && bin.Enabled;

    /// <summary>The letters a shelf code starts with (AA of AA01), to narrow a long list; empty when it starts with a digit.</summary>
    public static string LetterPrefix(string code) => new([.. code.TakeWhile(char.IsAsciiLetter)]);

    /// <summary>Shown after a code change: the label already on the shelf now names the old code.</summary>
    public const string ReprintWarning = "Bu rafın basılmış etiketi artık eski kodu gösteriyor; yeniden basın.";

    /// <summary>The note shown on a phone, where the label page is not offered.</summary>
    public const string PrintFromComputer = "Etiket yazdırma bilgisayardan yapılır.";
}

/// <summary>
/// The bins picked on the Bins screen for the label page. Lives for the browser session (scoped), so a page reload
/// empties it and the label page asks to pick again.
/// </summary>
public sealed class LabelPrintSelection
{
    public IReadOnlyList<BinInfo> Bins { get; private set; } = [];

    public void Set(IEnumerable<BinInfo> bins) => Bins = [.. bins.Where(BinNames.IsPrintable)];
}
