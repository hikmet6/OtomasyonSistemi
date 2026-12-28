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
