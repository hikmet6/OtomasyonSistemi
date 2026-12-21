using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests.Stock;

public sealed class BatchFingerprintTests
{
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Supplier = Guid.NewGuid();
    private static readonly DateOnly Date = new(2026, 12, 7);

    [Fact]
    public void The_same_entry_gives_the_same_fingerprint() =>
        Assert.Equal(Of(), Of());

    [Fact]
    public void The_fingerprint_is_32_bytes() => Assert.Equal(32, Of().Length);

    [Fact]
    public void A_lot_is_trimmed_and_compared_in_capitals()
    {
        Assert.Equal(Of(lot: "AB12"), Of(lot: "  ab12 "));
        Assert.Equal(Of(lot: null), Of(lot: "   "));
    }

    [Fact]
    public void A_lot_in_capitals_keeps_an_i_under_the_turkish_culture()
    {
        var invariant = Of(lot: "lot-i");
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            Assert.Equal(invariant, Of(lot: "lot-i"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void The_cost_is_compared_rounded_to_four_decimals()
    {
        Assert.Equal(Of(cost: 12.5m), Of(cost: 12.50000m));
        Assert.Equal(Of(cost: 12.50001m), Of(cost: 12.5m));
        Assert.NotEqual(Of(cost: 12.5001m), Of(cost: 12.5m));
    }

    [Fact]
    public void A_different_date_supplier_lot_document_or_cost_is_another_batch()
    {
        var baseline = Of();

        Assert.NotEqual(baseline, Of(date: Date.AddDays(-1)));
        Assert.NotEqual(baseline, Of(supplier: Guid.NewGuid()));
        Assert.NotEqual(baseline, Of(noSupplier: true));
        Assert.NotEqual(baseline, Of(lot: "L1"));
        Assert.NotEqual(baseline, Of(document: new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid())));
        Assert.NotEqual(baseline, Of(cost: 1m));
        Assert.NotEqual(Of(cost: 1m, currency: "USD"), Of(cost: 1m, currency: "EUR"));
        Assert.NotEqual(Of(cost: 1m, rate: 35m), Of(cost: 1m, rate: 36m));
    }

    [Fact]
    public void Another_product_is_another_batch() =>
        Assert.NotEqual(Of(), BatchFingerprint.Compute(Guid.NewGuid(), Date, null, Supplier, DocumentRef.None, null, null, null));

    [Fact]
    public void The_next_generation_after_a_price_correction_is_another_batch_and_stays_the_same()
    {
        var first = Of(cost: 10m);

        Assert.Equal(first, BatchFingerprint.Generation(first, 1));
        Assert.NotEqual(first, BatchFingerprint.Generation(first, 2));
        Assert.NotEqual(BatchFingerprint.Generation(first, 2), BatchFingerprint.Generation(first, 3));
        Assert.Equal(BatchFingerprint.Generation(first, 2), BatchFingerprint.Generation(Of(cost: 10m), 2));
    }

    private static byte[] Of(
        DateOnly? date = null, string? lot = null, Guid? supplier = null, bool noSupplier = false, DocumentRef document = default, decimal? cost = null,
        string? currency = null, decimal? rate = null) =>
        BatchFingerprint.Compute(Product, date ?? Date, lot, noSupplier ? null : supplier ?? Supplier,
            document, cost, currency, rate);
}
