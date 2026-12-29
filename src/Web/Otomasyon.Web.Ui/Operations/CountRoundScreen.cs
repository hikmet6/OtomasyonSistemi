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

    /// <summary>Back to its page, from a count that was opened on the way through it.</summary>
    public const string Back = "Tam sayıma dön";

    /// <summary>What its progress bar is called for who does not see it.</summary>
    public const string ProgressName = "Tam sayım ilerlemesi";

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

    /// <summary>
    /// Its page as the user left it: under which filter, at which place looked for, and at which place of the list. That is
    /// <paramref name="seenId"/>, the place last opened, or else <paramref name="countedId"/>, the one the user counted last, after which
    /// "Sıradaki raf" goes on; a place and not its count, which it loses when it is cancelled. All of it stands in the address, so a
    /// reload and the browser's back button find it again.
    /// </summary>
    public static string Address(Guid id, CountRoundFilter? filter = null, Guid? placeId = null, Guid? seenId = null, Guid? countedId = null) =>
        $"/sayim/tam/{id}" + Query(
            ("durum", filter is { } chosen ? NameOf(chosen) : null), ("yer", placeId?.ToString()), ("son", seenId?.ToString()), ("saydigim", countedId?.ToString()));

    /// <summary>A count opened on the way through a full count: it knows the way back, and the filter to go back to.</summary>
    public static string CountAddress(Guid countId, Guid? roundId, CountRoundFilter? filter = null) =>
        $"/sayim/{countId}" + (roundId is { } round ? Query(("tam", round.ToString()), ("durum", filter is { } chosen ? NameOf(chosen) : null)) : string.Empty);

    private static string Query(params (string Name, string? Value)[] parts) =>
        string.Join('&', parts.Where(p => p.Value is not null).Select(p => $"{p.Name}={p.Value}")) is { Length: > 0 } query ? "?" + query : string.Empty;

    private static string NameOf(CountRoundFilter filter) => filter switch
    {
        CountRoundFilter.NotCounted => "sayilmadi",
        CountRoundFilter.Counting => "sayiliyor",
        CountRoundFilter.Pending => "onay",
        CountRoundFilter.Counted => "sayildi",
        _ => "tumu",
    };

    /// <summary>The filter an address names; null for none, or one that is not known.</summary>
    public static CountRoundFilter? FilterOf(string? name) =>
        Enum.GetValues<CountRoundFilter>().Where(f => NameOf(f) == name).Select(f => (CountRoundFilter?)f).FirstOrDefault();

    /// <summary>An id of an address; null for none, or a text that is no id.</summary>
    public static Guid? IdOf(string? text) => Guid.TryParse(text, out var id) ? id : null;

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
    /// counts, from the start when none is after it; the first of all without a current one. The current one itself comes last: it is
    /// there when its count was cancelled or the user would not begin it. Null when none is left.
    /// </summary>
    public static CountRoundPlace? NextPlace(IReadOnlyList<CountRoundPlace> places, Guid? currentBinId) =>
        After(places, currentBinId).FirstOrDefault(p => p.State == CountRoundPlaceState.NotCounted);

    /// <summary>
    /// The place whose count an approver takes next: the first that waits after <paramref name="currentBinId"/>, as <see cref="NextPlace"/>;
    /// never the count they are at, but another one of the same shelf.
    /// </summary>
    public static CountRoundPlace? NextWaiting(IReadOnlyList<CountRoundPlace> places, Guid currentBinId, Guid currentCountId) =>
        After(places, currentBinId).FirstOrDefault(p => p.CountId is { } count && count != currentCountId && Matches(CountRoundFilter.Pending, p.State));

    /// <summary>The places from the one after the current to the end, then from the start to the current.</summary>
    private static IEnumerable<CountRoundPlace> After(IReadOnlyList<CountRoundPlace> places, Guid? currentBinId)
    {
        var passed = places.TakeWhile(p => p.BinId != currentBinId).Count() + 1;
        return passed > places.Count ? places : places.Skip(passed).Concat(places.Take(passed));
    }

    /// <summary>The places an ended one leaves uncounted: the first ones by name, so that a few hundred do not push the list off the screen.</summary>
    public static string NotCountedNames(IReadOnlyList<CountRoundPlace> places)
    {
        const int Named = 30;
        return string.Join(", ", places.Take(Named).Select(p => BinNames.Place(p.BinCode))) + (places.Count > Named ? $" ve {places.Count - Named} yer daha" : string.Empty);
    }

    /// <summary>The question before it ends; how many places stay uncounted, and that their stock stays as it is.</summary>
    public static string CloseQuestion(int uncounted) => uncounted == 0
        ? "Bütün yerler sayıldı. Tam sayım bitirilsin mi?"
        : $"{uncounted} yer sayılmadı; stokları olduğu gibi kalır. Tam sayım yine de bitirilsin mi?";

    /// <summary>What to know before it begins (K15); none of it stops anybody.</summary>
    public static IReadOnlyList<string> Warnings(int putBacks, CountSummary? counts) =>
    [
        .. putBacks > 0 ? [$"Rafa geri alınacak {putBacks} belge var; malı rafa konmuş ama yazılmamış olabilir. Önce onları bitirin."] : Array.Empty<string>(),
        // What waits for approval is open, too.
        .. counts is not null && counts.Open - counts.PendingApproval is > 0 and var counting ? [$"{counting} yer şu an sayılıyor; tam sayım başladıktan sonra biterse sayılmış olur."] : Array.Empty<string>(),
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
