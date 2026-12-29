namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>The bounds of a distribution list; the API enforces them.</summary>
public static class DistributionListLimits
{
    public const int MaxOrders = 50;
}

/// <summary>What became of an order of a distribution list while the list was open. Derived, never stored.</summary>
public enum DistributionState
{
    NotDelivered = 1,

    /// <summary>Some of what the list has of it was delivered.</summary>
    Partly = 2,

    Delivered = 3,

    /// <summary>The order was cancelled and nothing of it was delivered from the list.</summary>
    Cancelled = 4,
}

/// <summary>
/// Makes a distribution list (Dağıtım listesi, T2-09, K7) of orders of one location, in the order they are named. The list's id is
/// made from the key, so the same form sent again is answered with the list it made.
/// </summary>
public sealed record CreateDistributionListRequest(string? IdempotencyKey, Guid BranchId, IReadOnlyList<Guid>? OrderIds);

/// <summary>A distribution list (<c>DL-000001</c>) in a list; <see cref="DeliveredCount"/> of its orders were delivered in full.</summary>
public sealed record DistributionListItem(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    DateTimeOffset? ClosedAt,
    string? ClosedByName,
    int OrderCount,
    int DeliveredCount)
{
    public bool IsOpen => ClosedAt is null;
}

public sealed record DistributionListPage(int Total, IReadOnlyList<DistributionListItem> Items);

/// <summary>
/// A product of an order as the list has it, in base units: <see cref="Quantity"/> lay ready when the list was made,
/// <see cref="Delivered"/> was given to the customer while the list was open.
/// </summary>
public sealed record DistributionGoods(
    Guid ProductId, string InternalCode, string Designation, string BaseUnitName, decimal Quantity, decimal Delivered)
{
    /// <summary>
    /// What "Seçilenleri teslim et" may give now: what the list has left of it, and no more than the order holds for its customer.
    /// </summary>
    public decimal Deliverable { get; init; }
}

/// <summary>A delivery slip (<c>TF-000001</c>) written for an order while its list was open.</summary>
public sealed record DistributionSlip(Guid Id, string Code, DateTimeOffset CreatedAt);

/// <summary>An order of a distribution list with its goods and what became of them.</summary>
public sealed record DistributionOrder(
    Guid OrderId,
    string Code,
    Guid PartyId,
    string PartyCode,
    string PartyName,
    string? Note,
    DistributionState State,
    IReadOnlyList<DistributionGoods> Goods)
{
    /// <summary>The slips, the oldest first; empty for a user who may not see slips.</summary>
    public IReadOnlyList<DistributionSlip> Slips { get; init; } = [];
}

/// <summary>A distribution list with its orders in the order they were chosen. It never carries a price, an address or a telephone number.</summary>
public sealed record DistributionListDetail(DistributionListItem Header, string BranchName, IReadOnlyList<DistributionOrder> Orders)
{
    /// <summary>The company, for the head of the printed list.</summary>
    public string CompanyName { get; init; } = string.Empty;

    /// <summary>The caller may operate at the location; the screens ask for the permission besides.</summary>
    public bool CanOperate { get; init; }
}

/// <summary>The words of the distribution lists.</summary>
public static class DistributionListTexts
{
    public const string Title = "Dağıtım Listeleri";

    public const string One = "Dağıtım listesi";

    public const string Open = "Açık";

    public const string Closed = "Kapandı";

    public static string State(DistributionState state) => state switch
    {
        DistributionState.Delivered => "Teslim edildi",
        DistributionState.Partly => "Kısmen teslim edildi",
        DistributionState.Cancelled => OrderTexts.Cancelled,
        _ => "Teslim edilmedi",
    };
}
