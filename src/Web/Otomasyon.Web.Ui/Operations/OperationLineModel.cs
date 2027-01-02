using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// One line of a stock operation form as the user fills it (issue 11). <see cref="ToLine"/> writes only the fields the
/// operation takes (the API refuses the others), so one model serves every screen.
/// </summary>
public sealed class OperationLineModel : IPricedLine
{
    private int version;

    public ProductStockForm? Product { get; set; }

    public decimal? Quantity { get; set; }

    /// <summary>The unit counted in; null is the base unit.</summary>
    public Guid? UnitId { get; set; }

    /// <summary>The shelf goods are taken from; null leaves it to the smart pick where the operation allows.</summary>
    public BinInfo? FromBin { get; set; }

    /// <summary>The batch and condition of a bin row the user chose (Raf Taşı, Muhafaza Değiştir, Hasarlı).</summary>
    public Guid? FromBatchId { get; set; }

    public Guid? FromConditionId { get; set; }

    public BinInfo? ToBin { get; set; }

    public Guid? ToConditionId { get; set; }

    public string? LotNo { get; set; }

    /// <summary>The day the goods came; it begins with today as the server counts it, in Istanbul.</summary>
    public DateTime? ReceiptDate { get; set; } = ReservationDates.Picker(ReservationDates.Today(DateTimeOffset.UtcNow));

    public decimal? UnitPrice { get; set; }

    public string Currency { get; set; } = OperationTexts.DefaultCurrency;

    public decimal? Rate { get; set; }

    /// <summary>"Raf seç": the user names the shelf instead of taking the suggestion.</summary>
    public bool ChooseBin { get; set; }

    /// <summary>Where the smart pick would take the quantity from (Stok Çıkış).</summary>
    public IReadOnlyList<PickSuggestionInfo> Suggestions { get; set; } = [];

    /// <summary>The product's stock at the visible locations, read when it is chosen.</summary>
    public ProductStockLevels? Levels { get; set; }

    public LastSalePrice? LastPrice { get; set; }

    public string PriceUnit => UnitName(UnitId);

    /// <summary>"125,00 TL / adet · 03.11.2026".</summary>
    public string? LastPriceText => LastPrice is { } last
        ? $"{SalePriceScreen.PriceText(last.UnitPrice, last.Currency)} / {UnitName(last.UnitId)} · {OperationTexts.Date(last.Date)}"
        : null;

    /// <summary>The line's last price reads: a changed customer or product drops an answer still on its way (review 11, M2).</summary>
    public LatestRead PriceRead { get; } = new();

    /// <summary>The chosen product's stock reads: choosing another product drops an answer still on its way (review 11, M2).</summary>
    public LatestRead ProductRead { get; } = new();

    /// <summary>The line has something the user would lose: a shelf or a day alone is none.</summary>
    public bool Entered => Product is not null || Quantity is not null;

    /// <summary>The quantity in base units, as the suggestion and the "Rafta 3 var" band count it.</summary>
    public decimal? BaseQuantity => Quantity is not { } quantity ? null
        : UnitId is { } unit && Product?.Units.FirstOrDefault(u => u.UnitId == unit) is { } other ? quantity * other.Factor
        : quantity;

    public string BaseUnitName => Product?.BaseUnitName ?? string.Empty;

    /// <summary>The unit a last sale price is per: its name.</summary>
    public string UnitName(Guid? unitId) =>
        unitId is { } id && Product?.Units.FirstOrDefault(u => u.UnitId == id) is { } unit ? unit.Name : BaseUnitName;

    /// <summary>A new number for each read started, so an answer for an older state of the line is dropped.</summary>
    public int NextVersion() => ++version;

    public bool IsCurrent(int asked) => asked == version;

    /// <summary>The line as the operation's endpoint takes it; <paramref name="mayPrice"/> says the user may write a price.</summary>
    public OperationLine ToLine(StockOperationKind kind, bool mayPrice)
    {
        var productId = Product?.ProductId ?? Guid.Empty;
        var quantity = Quantity ?? 0;
        var tracked = Product?.TracksStorageCondition == true;
        var lot = Product?.AllowsLotNumber == true && !string.IsNullOrWhiteSpace(LotNo) ? LotNo.Trim() : null;
        DateOnly? receipt = ReceiptDate is { } date ? DateOnly.FromDateTime(date) : null;
        var chosenSource = ChooseBin ? FromBin?.Id : null;
        return kind switch
        {
            StockOperationKind.Entry => Priced(new OperationLine(productId, quantity, UnitId, ToBinId: ToBin?.Id, ToConditionId: tracked ? ToConditionId : null,
                LotNo: lot, ReceiptDate: receipt), mayPrice),
            StockOperationKind.Adjustment => new OperationLine(productId, quantity, UnitId, ToBinId: ToBin?.Id, ToConditionId: tracked ? ToConditionId : null,
                LotNo: lot, ReceiptDate: receipt),
            StockOperationKind.Sale => Priced(new OperationLine(productId, quantity, UnitId, FromBinId: chosenSource), mayPrice),
            StockOperationKind.Waste or StockOperationKind.InternalUse => new OperationLine(productId, quantity, UnitId, FromBinId: chosenSource),
            StockOperationKind.Damage => new OperationLine(productId, quantity, UnitId, FromBinId: FromBin?.Id, FromBatchId: FromBatchId, FromConditionId: FromConditionId),
            StockOperationKind.Move or StockOperationKind.Correction => new OperationLine(productId, quantity, UnitId,
                FromBinId: FromBin?.Id, FromBatchId: FromBatchId, FromConditionId: FromConditionId, ToBinId: ToBin?.Id),
            StockOperationKind.ConditionChange => new OperationLine(productId, quantity, UnitId,
                FromBinId: FromBin?.Id, FromBatchId: FromBatchId, FromConditionId: FromConditionId, ToConditionId: ToConditionId),
            StockOperationKind.Restore => new OperationLine(productId, quantity, UnitId, FromBatchId: FromBatchId, FromConditionId: FromConditionId,
                ToBinId: ToBin?.Id, ToConditionId: tracked ? ToConditionId : null),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    /// <summary>
    /// A line of a reservation or an order (Müşteri için ayır, Yeni sipariş, Ürün ekle): the price agreed for a user who may
    /// write one, and the shelf only when one was chosen (an order names none).
    /// </summary>
    public OperationLine ToOrderLine(bool mayPrice) =>
        Priced(new OperationLine(Product?.ProductId ?? Guid.Empty, Quantity ?? 0, UnitId, FromBinId: ChooseBin ? FromBin?.Id : null), mayPrice);

    /// <summary>
    /// The line with the price typed, for a user who may write one: one rule for Stok Giriş, Stok Çıkış, Hızlı İşlem and the
    /// orders. An empty price writes nothing, a lira price no rate.
    /// </summary>
    public OperationLine Priced(OperationLine written, bool mayPrice) => !mayPrice || UnitPrice is null
        ? written
        : written with { UnitPrice = UnitPrice, Currency = Currency, Rate = Currency == OperationTexts.DefaultCurrency ? null : Rate };

    /// <summary>The price typed was agreed for one product and one customer: with another of either it goes (T2-04, P-2).</summary>
    public void ClearPrice() => (UnitPrice, Currency, Rate) = (null, OperationTexts.DefaultCurrency, null);

    /// <summary>
    /// Reads "Son satış" for the customer; without one there is nothing to ask. An answer for an older customer or product is
    /// dropped, so the hint always names the customer on the form (review 11, M2). For a user who may see prices only.
    /// </summary>
    public async Task ReadLastPriceAsync(IStockOperationsClient operations, Guid? customerId)
    {
        var asked = PriceRead.Start();
        LastPrice = null;
        if (customerId is not { } customer || Product is not { } product)
        {
            return;
        }

        var result = await operations.GetLastSalePriceAsync(customer, product.ProductId);
        if (PriceRead.IsLatest(asked))
        {
            LastPrice = result.Value?.Price;
        }
    }
}
