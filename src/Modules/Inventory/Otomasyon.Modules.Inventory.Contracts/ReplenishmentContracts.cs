namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// A card the receiving location is short of (İkmal Önerisi, T2-07), in the card's base unit: what it has to sell
/// (<paramref name="Available"/>), what comes to it on open transfers (<paramref name="OnTheWay"/> has left the sender,
/// <paramref name="Requested"/> has not), its <paramref name="Min"/> and <paramref name="Max"/>, what the sending location has
/// <paramref name="Free"/>, and how much to send (<paramref name="Suggested"/>, above zero).
/// </summary>
public sealed record ReplenishmentItem(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BrandName,
    string BaseUnitName,
    bool AllowsFraction,
    decimal Available,
    decimal OnTheWay,
    decimal Requested,
    decimal Min,
    decimal? Max,
    decimal Free,
    decimal Suggested);

/// <summary>
/// The suggestions by internal code, no more of them than one transfer takes (<see cref="TransferLimits.MaxLines"/>);
/// <paramref name="Total"/> counts them all. <paramref name="WithoutStock"/> counts the cards below their min of which the
/// sending location has nothing free.
/// </summary>
public sealed record ReplenishmentList(IReadOnlyList<ReplenishmentItem> Items, int Total, int WithoutStock);

/// <summary>
/// A card outside its levels at a location (Min Altı / Maks Üstü, T2-07), in its base unit: <paramref name="OnHand"/> (Eldeki)
/// is <paramref name="Available"/> with what open transfers bring, as the suggestion counts it, and
/// <paramref name="Difference"/> how far it is below <paramref name="Min"/> or above <paramref name="Max"/>.
/// </summary>
public sealed record MinMaxRow(
    Guid BranchId,
    string BranchCode,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BrandName,
    string BaseUnitName,
    bool IsActive,
    decimal Available,
    decimal OnTheWay,
    decimal Requested,
    decimal OnHand,
    decimal? Min,
    decimal? Max,
    decimal Difference);

/// <summary>A page of the report by location code and internal code; <paramref name="Below"/> and <paramref name="Above"/> count both kinds under the same filters.</summary>
public sealed record MinMaxList(int Total, IReadOnlyList<MinMaxRow> Items, int Below, int Above);
