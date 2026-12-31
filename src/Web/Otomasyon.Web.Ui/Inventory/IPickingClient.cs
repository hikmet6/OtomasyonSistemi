using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which pick lists Toplama shows: open (default), closed, or all.</summary>
public enum PickListState
{
    Open,
    Closed,
    All,
}

/// <summary>One page of Toplama (the list or Ayrıntılı Liste: the same filters); <see cref="Code"/> finds a list's or an order's number.</summary>
public sealed record PickListQuery(PickListState State = PickListState.Open, Guid? BranchId = null, string? Code = null, int Skip = 0, int Take = 50)
{
    /// <summary>The filters as the Excel export reads them.</summary>
    public string? Filters() => ExcelQuery.Of([("state", State.ToString().ToLowerInvariant()), .. Conditions]);

    public string ToQueryString() => ExcelQuery.Of([("state", State.ToString().ToLowerInvariant()), ("skip", Skip), ("take", Take), .. Conditions])!;

    private (string, object?)[] Conditions => [("branchId", BranchId), ("q", Code)];
}

/// <summary>Turkish texts of the pick list screens.</summary>
public static class PickingTexts
{
    public const string Title = "Toplama Listeleri";

    /// <summary>A line whose suggested shelf no longer covers what is left (K8).</summary>
    public const string SuggestionChanged = "Öneri değişti";

    /// <summary>
    /// The suggested shelf waits for its count (T2-05, K8). Nothing is said of what the system has there: the worker has just
    /// seen otherwise, and the one who counts must not know it (B-1).
    /// </summary>
    public static string CountPending(string? binCode) => $"{(IsIncoming(binCode) ? PlaceName(binCode) : "Raf")} sayım bekliyor";

    /// <summary>"Bulunamadı" (T2-05): the button, the mark, and the reason a list with one is closed with.</summary>
    public const string NotFound = "Bulunamadı";

    /// <summary>A line no shelf was found for (K4).</summary>
    public const string ChooseShelf = "Raf seçin";
    public const string ChooseCondition = "Muhafazayı seçin.";

    /// <summary>What a shelf holds could not be read; saving tries again.</summary>
    public const string ShelfNotRead = "Raftaki mal okunamadı; kaydederken yeniden denenir.";

    /// <summary>The place of a line as the screens name it: the shelf's code, "Gelenler", or that one must be chosen.</summary>
    public static string PlaceName(string? binCode) => binCode switch
    {
        null => ChooseShelf,
        BinAreas.IncomingCode => BinNames.KindOf(BinKind.Incoming),
        _ => binCode,
    };

    private static bool IsIncoming(string? binCode) => binCode == BinAreas.IncomingCode;

    /// <summary>"AA01 rafında", "Gelenler'de".</summary>
    public static string At(string binCode) => IsIncoming(binCode) ? "Gelenler'de" : $"{binCode} rafında";

    /// <summary>What "Bulunamadı" asks before it is written.</summary>
    public static string NotFoundQuestion(string binCode, PickListLineInfo line) =>
        $"{At(binCode)} {line.Designation} bulunamadı mı? Kalan {SearchNames.Number(line.Remaining)} {line.BaseUnitName}. {(IsIncoming(binCode) ? "Gelenler" : "Raf")} sayım listesine girer; stok değişmez.";

    /// <summary>What "Bulunamadı" asks when the answer of the line's last one was lost: the very same mark goes again.</summary>
    public static string RepeatQuestion(string binCode, PickListLineInfo line) =>
        $"{At(binCode)} {line.Designation} için gönderdiğiniz Bulunamadı yanıtsız kaldı. Aynı işaret yeniden gönderilsin mi?";

    public static string MarkDone(string binCode) => $"{(IsIncoming(binCode) ? "Gelenler" : $"{binCode} rafı")} sayım listesinde.";

    /// <summary>A mark the server had, but that stands no more; <paramref name="closed"/> when its shelf's task closed.</summary>
    public static string MarkGone(string binCode, ShelfMissInfo? closed) =>
        $"{PlaceName(binCode)}: işaret {(closed is null ? "geri alınmış" : $"artık açık değil, {MarkOutcome(closed)}")}. Mal hâlâ yoksa yeniden işaretleyin.";

    /// <summary>A quantity typed for the line and shelf that are said to be empty: found and not taken yet, or nothing at all.</summary>
    public static string TakeFirst(decimal quantity, string unit) =>
        $"Kutuda {SearchNames.Number(quantity)} {unit} yazılı. Aldıysanız önce Topla'ya basın; almadıysanız kutuyu temizleyin.";

    /// <summary>The panel stands at a shelf its line was marked at, by another device or before.</summary>
    public static string MarkedHere(string binCode) => $"{(IsIncoming(binCode) ? "Gelenler" : "Bu raf")} bu satır için Bulunamadı işaretli; sayım bekliyor.";

    /// <summary>A mark as its line shows it: "Eksik" when some of the goods had been taken from the shelf.</summary>
    public static string MarkName(bool isShort) => ShelfMissTexts.Name(isShort);

    /// <summary>What became of a mark's shelf; null while it waits for its count.</summary>
    public static string? MarkOutcome(ShelfMissInfo miss) => miss switch
    {
        { IsTaskOpen: true } => null,
        { CloseKind: CountTaskCloseKind.BinClosed } => "raf pasife alındı",
        { CountCode: { } code } => $"sayıldı ({code})",
        _ => "sayıldı",
    };

    /// <summary>What "Listeyi kapat" says of the goods: what is left of an order stays allocated to it, a transfer allocates nothing.</summary>
    public static string CloseHint(PickListDetail list) =>
        $"Toplanan mal Gidecekler'de kalır. {list.Lines.Count(l => l.Remaining > 0)} satırda kalan mal rafta{(IsTransfers(list.Header) ? string.Empty : ", siparişe tahsisli")} kalır; yeni bir listeyle toplanabilir.";

    /// <summary>What a list that has just closed says.</summary>
    public static string ClosedNotice(PickListItem list) => list.CloseKind switch
    {
        PickCloseKind.Completed => $"Liste tamamlandı; mal Gidecekler'de {(IsTransfers(list) ? "aracı" : "teslim")} bekliyor.",
        PickCloseKind.SourceDone => $"Liste kapandı: {(IsTransfers(list) ? "transferin" : "siparişin")} alacağı mal kalmadı.",
        _ => "Liste kapatıldı.",
    };

    /// <summary>The list was opened for a transfer, not for an order: only then the goods go to another location.</summary>
    public static bool IsTransfers(PickListItem list) => list.TargetBranchId is not null;
}

/// <summary>
/// The pick list API of T2-04 (Toplama listesi) as the screens use it. Every call returns a result instead of throwing; a
/// write answers with the list as it now stands.
/// </summary>
public interface IPickingClient
{
    Task<ApiResult<PickListDetail>> OpenAsync(OpenPickListRequest request);

    Task<ApiResult<PickListPage>> ListAsync(PickListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<PickListLinePage>> ListLinesAsync(PickListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<PickListDetail>> GetAsync(Guid id);

    Task<ApiResult<PickResult>> PickAsync(Guid id, PickRequest request);

    Task<ApiResult<PickListDetail>> CloseAsync(Guid id, ClosePickListRequest request);

    /// <summary>"Bulunamadı" (T2-05): the goods of a line are not on a shelf; the shelf asks for a count.</summary>
    Task<ApiResult<PickListDetail>> MarkMissingAsync(Guid id, MarkMissingRequest request);

    /// <summary>"Geri al" of a mark while its shelf waits for the count; again after a lost answer it changes nothing.</summary>
    Task<ApiResult<PickListDetail>> WithdrawMissAsync(Guid id, Guid missId);
}
