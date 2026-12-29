namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>The bounds of a full count; the API enforces them.</summary>
public static class CountRoundLimits
{
    public const int NoteLength = 200;
}

/// <summary>
/// Where a place (a shelf, Gelenler, Hasarlı) of a full count stands (T2-10, K9). Derived from the place's counts, never stored;
/// a cancelled count is none.
/// </summary>
public enum CountRoundPlaceState
{
    /// <summary>Sayılmadı: no count of it was finished since the full count began.</summary>
    NotCounted = 1,

    /// <summary>Sayılıyor: someone counts it now.</summary>
    Counting = 2,

    /// <summary>Onay bekliyor: counted since the full count began; an approver decides.</summary>
    Pending = 3,

    /// <summary>Eski sayım onay bekliyor: a count finished before the full count began still waits, so the place is not counted yet.</summary>
    EarlierPending = 4,

    /// <summary>Sayıldı: counted since the full count began, and closed.</summary>
    Counted = 5,
}

/// <summary>
/// Begins a full count (Tam sayım, T2-10, K7) of a location. Its id is made from the key, so the same form sent again is answered
/// with the one it began.
/// </summary>
public sealed record StartCountRoundRequest(string? IdempotencyKey, Guid BranchId, string? Note = null);

/// <summary>
/// Ends a full count. <see cref="ConfirmUncounted"/> is how many places the user was told nobody counted, null when not asked yet: with
/// more of them by then it asks again. Their stock stays as it is.
/// </summary>
public sealed record CloseCountRoundRequest(int? ConfirmUncounted = null);

/// <summary>
/// A full count (<c>TS-000001</c>) in a list: <see cref="FinishedCount"/> of its <see cref="PlaceCount"/> places were counted since
/// it began, whether or not the count was approved yet. Blind, as all of this file: no quantity, no word on what is in stock.
/// </summary>
public sealed record CountRoundItem(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    DateTimeOffset StartedAt,
    string? StartedByName,
    DateTimeOffset? ClosedAt,
    string? ClosedByName,
    string? Note,
    int PlaceCount,
    int FinishedCount)
{
    public bool IsOpen => ClosedAt is null;
}

public sealed record CountRoundPage(int Total, IReadOnlyList<CountRoundItem> Items);

/// <summary>
/// A place of a full count: its shelves in walking order, then Gelenler and Hasarlı. The count is the one that says where it stands;
/// none for a place not counted. Of an ended full count, the code the place had then.
/// </summary>
public sealed record CountRoundPlace(
    Guid BinId, string BinCode, BinKind Kind, CountRoundPlaceState State, string? CounterName, Guid? CountId, string? CountCode);

/// <summary>A full count with every place of it.</summary>
public sealed record CountRoundDetail(CountRoundItem Header, string BranchName, IReadOnlyList<CountRoundPlace> Places)
{
    /// <summary>The caller may operate at the location; the screens ask for the permission besides.</summary>
    public bool CanOperate { get; init; }
}

/// <summary>The words of the full count, shared by the API, its Excel file and the screens.</summary>
public static class CountRoundTexts
{
    public const string One = "Tam sayım";

    public const string Open = "Sürüyor";

    public const string Closed = "Bitti";

    public static string State(CountRoundPlaceState state) => state switch
    {
        CountRoundPlaceState.Counting => "Sayılıyor",
        CountRoundPlaceState.Pending => "Onay bekliyor",
        CountRoundPlaceState.EarlierPending => "Eski sayım onay bekliyor",
        CountRoundPlaceState.Counted => "Sayıldı",
        _ => "Sayılmadı",
    };

    /// <summary>What the place is: "Raf", or the area's name.</summary>
    public static string Kind(BinKind kind) => kind == BinKind.Shelf ? "Raf" : MovementTexts.AreaName(kind);

    /// <summary>Why a full count cannot end: a count of the location is open. Its page shows them under the filters named.</summary>
    public static string OpenCounts(int count) => $"{count} sayım açık ya da onay bekliyor. {State(CountRoundPlaceState.Counting)} ve {State(CountRoundPlaceState.Pending)} süzgeçlerine bakın.";

    /// <summary>What ending it asks when places were not counted.</summary>
    public static string Uncounted(int count) => $"{count} yer sayılmadı; stokları olduğu gibi kalır. Bitirmek için onaylayın.";

    /// <summary>Whether somebody has a count of the place open, so that the full count cannot end.</summary>
    public static bool HasOpenCount(CountRoundPlaceState state) =>
        state is CountRoundPlaceState.Counting or CountRoundPlaceState.Pending or CountRoundPlaceState.EarlierPending;
}
