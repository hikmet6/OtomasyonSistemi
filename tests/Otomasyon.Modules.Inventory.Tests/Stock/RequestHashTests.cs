using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests.Stock;

public sealed class RequestHashTests
{
    private static readonly Guid ProductA = Guid.NewGuid();
    private static readonly Guid ProductB = Guid.NewGuid();
    private static readonly Guid Bin = Guid.NewGuid();

    private static readonly PostingRequest Request = new(
        MovementKind.Receipt,
        [
            new PostingLine(ProductA, 2m, To: new StockTarget(Bin), Batch: new NewBatch(new DateOnly(2026, 12, 1), "L1")),
            new PostingLine(ProductB, 16m, To: new StockTarget(Bin)),
        ],
        "anahtar-1",
        Note: "not");

    [Fact]
    public void The_same_request_gives_the_same_hash() =>
        Assert.Equal(RequestHash.Compute(Request), RequestHash.Compute(Request with { Lines = [.. Request.Lines] }));

    [Fact]
    public void The_hash_is_32_bytes() => Assert.Equal(32, RequestHash.Compute(Request).Length);

    [Fact]
    public void The_line_order_matters() =>
        Assert.NotEqual(RequestHash.Compute(Request), RequestHash.Compute(Request with { Lines = [Request.Lines[1], Request.Lines[0]] }));

    [Fact]
    public void Every_field_matters()
    {
        var baseline = RequestHash.Compute(Request);
        PostingRequest[] changed =
        [
            Request with { Kind = MovementKind.OpeningBalance },
            Request with { Note = "başka" },
            Request with { Reason = "neden" },
            Request with { PartyId = Guid.NewGuid() },
            Request with { Document = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid()) },
            Request with { Lines = [Request.Lines[0] with { Quantity = 3m }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { UnitId = Guid.NewGuid() }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { To = new StockTarget(Guid.NewGuid()) }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { To = new StockTarget(Bin, Guid.NewGuid()) }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { Batch = new NewBatch(new DateOnly(2026, 12, 1), "L2") }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { Batch = new NewBatch(new DateOnly(2026, 12, 1), "L1", Guid.NewGuid()) }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { Price = new LinePrice(5m) }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { From = new StockSource(BinId: Bin) }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { From = new StockSource(BinId: Bin, BroughtBy: new DocumentRef(DocumentKind.GoodsReceipt, Bin)) }, Request.Lines[1]] },
            Request with { Lines = [Request.Lines[0] with { From = new StockSource(BinId: Bin, Document: new DocumentRef(DocumentKind.GoodsReceipt, Bin)) }, Request.Lines[1]] },
        ];

        Assert.All(changed, request => Assert.NotEqual(baseline, RequestHash.Compute(request)));
        Assert.Equal(changed.Length, changed.Select(r => Convert.ToHexString(RequestHash.Compute(r))).Distinct().Count());
    }

    [Fact]
    public void The_key_itself_is_not_part_of_the_hash() =>
        Assert.Equal(RequestHash.Compute(Request), RequestHash.Compute(Request with { IdempotencyKey = "anahtar-2" }));

    [Fact]
    public void A_quantity_written_with_trailing_zeros_is_the_same() =>
        Assert.Equal(
            RequestHash.Compute(Request),
            RequestHash.Compute(Request with { Lines = [Request.Lines[0] with { Quantity = 2.000m }, Request.Lines[1]] }));
}
