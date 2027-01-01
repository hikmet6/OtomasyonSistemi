namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A delivery slip (Teslim fişi, T2-04 K13): a numbered, thin record over one movement that gave goods to a customer, a
/// delivery of an order or a sale at the counter. It has no lines of its own: product, quantity and unit are the ledger's
/// and the price is the sale price that stands. Only added, never changed; that it was undone is read from the ledger.
/// </summary>
internal sealed class DeliveryNote
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>TF-000001</c>; one series for every location, deliveries and counter sales alike.</summary>
    public string Code { get; set; } = string.Empty;

    public Guid BranchId { get; set; }

    public Guid PartyId { get; set; }

    /// <summary>The order or reservation it was delivered for; null for a sale at the counter.</summary>
    public Guid? OrderId { get; set; }

    /// <summary>The Deliver or Sale movement; each has exactly one slip.</summary>
    public Guid MovementId { get; set; }

    /// <summary>"Teslim alan", when it was written.</summary>
    public string? ReceivedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }
}

/// <summary>
/// One write of a written sale's price (T2-04 K25, owner answer S29), per base unit, for a product of a movement; the
/// ledger keeps the price it was sold at. The highest <see cref="Sequence"/> with a price is the price that stands. One that is
/// <see cref="RateOnly"/> writes only the exchange rate of a currency and leaves the price, and so every amount, as it was
/// (<see cref="Operations.SalePriceRules"/>). Only added.
/// </summary>
internal sealed class SalePriceCorrection
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid MovementId { get; set; }

    public Guid ProductId { get; set; }

    /// <summary>1 for the first write of the movement's product, then one more each time.</summary>
    public int Sequence { get; set; }

    /// <summary>Empty when only a rate was written.</summary>
    public decimal? UnitPrice { get; set; }

    public string Currency { get; set; } = "TRY";

    public decimal? Rate { get; set; }

    /// <summary>No price: <see cref="Rate"/> goes to the lines whose price stands in <see cref="Currency"/>.</summary>
    public bool RateOnly { get; set; }

    /// <summary>The price this write replaced; empty when there was none or the movement's lines had different ones.</summary>
    public decimal? PreviousUnitPrice { get; set; }

    public string? PreviousCurrency { get; set; }

    public decimal? PreviousRate { get; set; }

    /// <summary>
    /// How many base units the unit is that the movement's lines were entered in, when a line split over balances does not
    /// say it itself (its entered quantity is empty); the reports turn the price into one per entered unit with it.
    /// </summary>
    public decimal? EnteredFactor { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }
}
