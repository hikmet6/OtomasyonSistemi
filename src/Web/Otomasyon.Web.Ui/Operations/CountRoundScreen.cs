using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>The places a full count's screen shows.</summary>
public enum CountRoundFilter
{
    All,
    NotCounted,
    Counting,
    Pending,
    Counted,
}

/// <summary>The words and small readings of the full count's screens (T2-10, K7 to K15); those the API shares are <see cref="CountRoundTexts"/>.</summary>
public static class CountRoundScreen
{
    /// <summary>Its tab in Raf Sayımı.</summary>
    public const string ListPath = "/sayim?sekme=tam";

    public const string Start = "Tam sayımı başlat";

    public const string Close = "Tam sayımı bitir";

    public const string Next = "Sıradaki raf";

    /// <summary>What "Sonraki raf" and "Sıradaki raf" say when none is left.</summary>
    public const string NoneLeft = "Tam sayımda sayılmamış yer kalmadı.";

    public const string NotInIt = "Bu yer bu tam sayımda yok.";

    /// <summary>Said where counts wait for an approver (K12).</summary>
    public const string PendingLocked = "Onay bekleyen raflar onaylanana kadar kilitli kalır.";

    /// <summary>What a full count is, before it begins.</summary>
    public const string StartNote = "Bütün raflar, Gelenler ve Hasarlı sayılır; her biri ayrı açılır, satış sürer. Raflar boş da olsa sayılır.";

    /// <summary>What no count finds (K15).</summary>
    public const string NotCountedGoods = "Kontrolü bitmemiş mal ve teslim alınmamış koliler sayılmaz.";

    public const string DocumentGoods = "Belge malı kontrolü";

    /// <summary>What to do with goods set aside for a document that are not as booked (K14).</summary>
    public const string DocumentGoodsHelp =
        "Mal eksikse belgeden \"Rafa geri al\" ile bir rafa yazın, sonra o rafı sayın. Fazlaysa rafa koyun; rafın sayımı bulur.";

    public static string Address(Guid id) => $"/sayim/tam/{id}";

    /// <summary>"124 / 210 yer".</summary>
    public static string Progress(CountRoundItem round) => $"{round.FinishedCount} / {round.PlaceCount} yer";

    public static double Percent(CountRoundItem round) => round.PlaceCount == 0 ? 0 : 100.0 * round.FinishedCount / round.PlaceCount;

    /// <summary>The filter chips' words; a count of before the full count that still waits is found under "Onay bekliyor".</summary>
    public static string FilterName(CountRoundFilter filter) => filter switch
    {
        CountRoundFilter.NotCounted => CountRoundTexts.State(CountRoundPlaceState.NotCounted),
        CountRoundFilter.Counting => CountRoundTexts.State(CountRoundPlaceState.Counting),
        CountRoundFilter.Pending => CountRoundTexts.State(CountRoundPlaceState.Pending),
        CountRoundFilter.Counted => CountRoundTexts.State(CountRoundPlaceState.Counted),
        _ => "Tümü",
    };

    public static bool Matches(CountRoundFilter filter, CountRoundPlaceState state) => filter switch
    {
        CountRoundFilter.NotCounted => state == CountRoundPlaceState.NotCounted,
        CountRoundFilter.Counting => state == CountRoundPlaceState.Counting,
        CountRoundFilter.Pending => state is CountRoundPlaceState.Pending or CountRoundPlaceState.EarlierPending,
        CountRoundFilter.Counted => state == CountRoundPlaceState.Counted,
        _ => true,
    };

    /// <summary>
    /// The place to count next: the first one after <paramref name="currentBinId"/> in the full count's order that nobody counted or
    /// counts, from the start when none is after it; the first of all without a current one. Null when none is left.
    /// </summary>
    public static CountRoundPlace? NextPlace(IReadOnlyList<CountRoundPlace> places, Guid? currentBinId)
    {
        var current = places.TakeWhile(p => p.BinId != currentBinId).Count();
        bool Free(CountRoundPlace place) => place.State == CountRoundPlaceState.NotCounted && place.BinId != currentBinId;
        return places.Skip(current + 1).FirstOrDefault(Free) ?? places.FirstOrDefault(Free);
    }

    /// <summary>The question before it ends; how many places stay uncounted, and that their stock stays as it is.</summary>
    public static string CloseQuestion(int uncounted) => uncounted == 0
        ? "Bütün yerler sayıldı. Tam sayım bitirilsin mi?"
        : $"{uncounted} yer sayılmadı; stokları olduğu gibi kalır. Tam sayım yine de bitirilsin mi?";

    /// <summary>What to know before it begins (K15); none of it stops anybody.</summary>
    public static IReadOnlyList<string> Warnings(int putBacks, CountSummary? counts) =>
    [
        .. putBacks > 0 ? [$"Rafa geri alınacak {putBacks} belge var; malı rafa konmuş ama yazılmamış olabilir. Önce onları bitirin."] : Array.Empty<string>(),
        .. counts is { Open: > 0 } ? [$"{counts.Open} sayım açık; tam sayım başladıktan sonra biterse o yer sayılmış olur."] : Array.Empty<string>(),
        .. counts is { PendingApproval: > 0 } ? [$"{counts.PendingApproval} sayım onay bekliyor; o yerler onaydan sonra yeniden sayılır."] : Array.Empty<string>(),
        NotCountedGoods,
    ];

    public static Color ColorOf(CountRoundPlaceState state) => state switch
    {
        CountRoundPlaceState.Counting => Color.Primary,
        CountRoundPlaceState.Pending or CountRoundPlaceState.EarlierPending => Color.Warning,
        CountRoundPlaceState.Counted => Color.Success,
        _ => Color.Default,
    };

    /// <summary>Raf İçeriği of an area where goods wait for their documents.</summary>
    public static string GoodsAddress(Guid branchId, BinKind area) =>
        ReportTexts.StockAddress(ReportTexts.BinContentsPath, new StockReportQuery(BranchId: branchId, BinKind: area));
}
