using System.Text.Json.Serialization;

namespace Otomasyon.Modules.Reporting.Contracts;

/// <summary>The money of one currency, two decimals. Currencies are never converted and never added up.</summary>
public sealed record ReportAmount(string Currency, decimal Amount);

/// <summary>A quantity in one base unit.</summary>
public sealed record ReportUnitQuantity(string BaseUnit, decimal Quantity);

/// <summary>
/// The totals of a sales report (T2-11): of everything the filters keep, not of the page. The amounts are added up from
/// the exact figures and rounded once, so the rows may differ from them by 0,01. <see cref="Amounts"/> and
/// <see cref="UnpricedLines"/> are written only for <c>Inventory.Price.View</c>: without it the names are not in the answer.
/// </summary>
public sealed record SaleTotals(IReadOnlyList<ReportUnitQuantity> Quantities)
{
    /// <summary>Per currency, in the order TRY, USD, EUR; empty when nothing sold has a price.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReportAmount>? Amounts { get; init; }

    /// <summary>"Fiyatsız satır": how often a card was sold in a sale without a price; a sale split over shelves counts once.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UnpricedLines { get; init; }
}

/// <summary>
/// Müşteri × Ürün and Ürün × Müşteri (T2-11): what one customer bought of one card, in its base unit. Satış and Teslim
/// count; a sale that was undone does not, in any period. A sale without a customer is one row of its own, named
/// "Müşterisiz" with no <see cref="PartyId"/>. Names are today's. The money fields follow <see cref="SaleTotals"/>.
/// </summary>
public sealed record SaleRow(
    Guid? PartyId,
    string? PartyCode,
    string PartyName,
    bool PartyIsActive,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BrandName,
    bool ProductIsActive,
    string BaseUnit,
    decimal Quantity,
    int SaleCount,
    DateTimeOffset LastSaleAt)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReportAmount>? Amounts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UnpricedLines { get; init; }
}

/// <summary>A page of customer and card pairs; the total and the totals are exact.</summary>
public sealed record SaleList(IReadOnlyList<SaleRow> Items, int Total, SaleTotals Totals);

/// <summary>What makes the cards of an Eşdeğer Grup Satışı row one row: a group kept by hand (Grup), an equivalence key (Anahtar), or nothing (Tek).</summary>
public enum SaleGroupKind
{
    Group = 1,
    Key = 2,
    Single = 3,
}

/// <summary>A card's share of an Eşdeğer Grup Satışı row, in the row's base unit.</summary>
public sealed record SaleGroupMember(Guid ProductId, string InternalCode, string Designation, string? BrandName, bool IsActive, decimal Quantity);

/// <summary>
/// Eşdeğer Grup Satışı (T2-11): the sales of the cards that are each other's equivalents, in one base unit; a group whose
/// cards are kept in two units is two rows with the same <see cref="GroupKey"/>. <see cref="Members"/> are the cards that
/// were sold, the most first. The same key under two root categories is two rows with one <see cref="Label"/>, which
/// <see cref="RootCategoryName"/> tells apart. The money fields follow <see cref="SaleTotals"/>.
/// </summary>
public sealed record SaleGroupRow(
    string GroupKey,
    string Label,
    SaleGroupKind Kind,
    string BaseUnit,
    decimal Quantity,
    int SaleCount,
    IReadOnlyList<SaleGroupMember> Members)
{
    /// <summary>The name of the root category the key belongs to; null for a group kept by hand and for a card alone.</summary>
    public string? RootCategoryName { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReportAmount>? Amounts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UnpricedLines { get; init; }
}

/// <summary>A page of Eşdeğer Grup Satışı; the total and the totals are exact.</summary>
public sealed record SaleGroupList(IReadOnlyList<SaleGroupRow> Items, int Total, SaleTotals Totals);
