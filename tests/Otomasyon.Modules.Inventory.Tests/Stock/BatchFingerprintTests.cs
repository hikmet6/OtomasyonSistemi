using System.Globalization;
using System.Security.Cryptography;
using System.Text;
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
    public void The_cost_is_compared_with_every_decimal_it_is_kept_with()
    {
        Assert.Equal(Of(cost: 12.5m), Of(cost: 12.50000000m));
        Assert.NotEqual(Of(cost: 12.5001m), Of(cost: 12.5m));
        Assert.NotEqual(Of(cost: 0.00125m), Of(cost: 0.00126m)); // 1,25 and 1,26 a metre of a card in millimetres
        Assert.NotEqual(Of(cost: 8.33333333m), Of(cost: 8.3333m));
        Assert.Equal(Of(cost: 8.333333331m), Of(cost: 8.33333333m)); // no column keeps a ninth
    }

    /// <summary>Batches written before costs had eight decimals must still be found: the text behind their fingerprint may not change.</summary>
    [Theory]
    [InlineData("0", "0.0000")]
    [InlineData("12.5", "12.5000")]
    [InlineData("8.3333", "8.3333")]
    [InlineData("1250", "1250.0000")]
    public void A_cost_of_four_decimals_keeps_the_fingerprint_it_had(string cost, string text)
    {
        var before = SHA256.HashData(Encoding.UTF8.GetBytes($"{Product:N}|2026-12-07||{Supplier:N}|{(int)DocumentRef.None.Kind}:{DocumentRef.None.Id:N}|{text}|TRY|-"));

        Assert.Equal(before, Of(cost: decimal.Parse(cost, CultureInfo.InvariantCulture)));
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
