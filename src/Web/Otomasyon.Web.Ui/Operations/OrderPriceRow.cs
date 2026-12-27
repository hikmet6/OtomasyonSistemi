using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// One product of "Fiyat düzenle" as the user fills it (T2-04, K20): the price of the document from now on, per the unit the
/// line has it in. An empty box takes the price off.
/// </summary>
public sealed class OrderPriceRow(OrderLine line) : IPricedLine
{
    /// <summary>What a written sale keeps, said where a document's price is changed (K20).</summary>
    public const string WrittenSaleHint = "Yazılmış satışın fiyatı teslim fişinden ya da Hareket Geçmişi'nden düzeltilir.";

    private readonly decimal? before = line.UnitPrice is { } price ? OperationTexts.Plain(price) : null;

    public OrderLine Line { get; } = line;

    public decimal? UnitPrice { get; set; } = line.UnitPrice is { } price ? OperationTexts.Plain(price) : null;

    public string Currency { get; set; } = line.Currency ?? OperationTexts.DefaultCurrency;

    public decimal? Rate { get; set; } = OperationTexts.Plain(line.Rate);

    public string PriceUnit => Line.PriceUnitName ?? Line.BaseUnitName;

    public string? LastPriceText => null;

    private decimal? SentRate => UnitPrice is null || Currency == OperationTexts.DefaultCurrency ? null : Rate;

    public bool Changed => UnitPrice != before
        || (UnitPrice is not null && (Currency != (Line.Currency ?? OperationTexts.DefaultCurrency) || SentRate != Line.Rate));

    /// <summary>Whether this box is the user's to write (K26): an empty price is filled by who writes orders, a written one needs its own permission.</summary>
    public bool MayWrite(bool mayFill, bool mayChange) => Line.UnitPrice is null ? mayFill : mayChange;

    /// <summary>Whether the order's screen offers "Fiyat düzenle": there is a box the user may write.</summary>
    public static bool AnyMayWrite(OrderDetail order, bool mayFill, bool mayChange) =>
        order.Header.IsOpen && order.Lines.Any(l => l.UnitPrice is null ? mayFill : mayChange);

    /// <summary>The rows a send carries, in the order the API counts its line errors.</summary>
    public static IReadOnlyList<OrderPriceRow> Sent(IReadOnlyList<OrderPriceRow> rows) => [.. rows.Where(r => r.Changed)];

    public static ChangeOrderPricesRequest Request(OrderDetail order, IReadOnlyList<OrderPriceRow> rows) => new(
        null, order.Header.Version,
        [.. Sent(rows).Select(r => new OrderPrice(r.Line.ProductId, r.UnitPrice, r.UnitPrice is null ? null : r.Currency, r.SentRate))]);
}
