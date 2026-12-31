namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>Permission keys of the delivery slips (Stok › Teslim Fişi).</summary>
public static class DeliveryNotePermissions
{
    /// <summary>The slips and their detail at the locations the user may see, and printing them.</summary>
    public const string View = "Inventory.DeliveryNotes.View";

    /// <summary>The slips as Excel; with <see cref="View"/>.</summary>
    public const string Export = "Inventory.DeliveryNotes.Export";
}

/// <summary>The words of the delivery slips, the same on the screens and in Excel.</summary>
public static class DeliveryNoteTexts
{
    public const string OfOrder = "Siparişli";

    public const string Counter = "Tezgah satışı";

    public const string Cancelled = "İptal edildi";

    /// <summary>A price in a foreign currency was written without its exchange rate.</summary>
    public const string NoRate = "Kur yok";

    public static string Source(bool ofOrder) => ofOrder ? OfOrder : Counter;
}

/// <summary>
/// A delivery slip (Teslim fişi, <c>TF-000001</c>; T2-04, K13) in a list: over one delivery of an order or one sale at the
/// counter (<see cref="OrderId"/> empty). <see cref="IsCancelled"/>: its movement was reversed; the slip and its number stay.
/// </summary>
public sealed record DeliveryNoteItem(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    Guid PartyId,
    string PartyCode,
    string PartyName,
    Guid? OrderId,
    string? OrderCode,
    Guid MovementId,
    string? ReceivedBy,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    bool IsCancelled,
    int ProductCount)
{
    /// <summary>A foreign price of it that stands has no exchange rate; only for a user who may see prices, and never on a cancelled slip.</summary>
    public bool LacksRate { get; init; }
}

public sealed record DeliveryNoteList(int Total, IReadOnlyList<DeliveryNoteItem> Items);

/// <summary>
/// A product of a slip, read from the ledger: the quantity in base units and, when every line was entered in one other unit,
/// in that unit. The price is the sale price that stands (K25), per base unit, and only there for a user who may see prices.
/// </summary>
public sealed record DeliveryNoteLine(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string Name,
    string BrandName,
    decimal Quantity,
    string BaseUnitName,
    decimal? EnteredQuantity,
    string? EnteredUnitName)
{
    public decimal? UnitPrice { get; init; }

    public string? Currency { get; init; }

    public decimal? Rate { get; init; }

    /// <summary>The product was sold at more than one price in this slip and none has replaced them.</summary>
    public bool HasMixedPrices { get; init; }

    /// <summary>The caller may write the price now, and whether it was written since the sale; only on a slip read by itself.</summary>
    public bool CanWritePrice { get; init; }

    public bool IsPriceCorrected { get; init; }

    /// <summary>How often the price was written since the sale; "Kur gir" sends it back.</summary>
    public int PriceSequence { get; init; }

    /// <summary>The price is in a foreign currency and has no exchange rate; false once the sale was reversed.</summary>
    public bool LacksRate { get; init; }

    /// <summary>
    /// The caller may write the rate alone, which leaves the price and the amount as they are; only on a slip read by itself. Not so
    /// for a product at several prices, or one whose amount the price per base unit does not give to the kuruş.
    /// </summary>
    public bool CanWriteRate { get; init; }
}

/// <summary>A slip with its products; <see cref="CancelledAt"/> is when its movement was reversed.</summary>
public sealed record DeliveryNoteDetail(DeliveryNoteItem Header, string BranchName, DateTimeOffset? CancelledAt, IReadOnlyList<DeliveryNoteLine> Lines)
{
    /// <summary>The company the slip is from, for its head.</summary>
    public string CompanyName { get; init; } = string.Empty;
}
