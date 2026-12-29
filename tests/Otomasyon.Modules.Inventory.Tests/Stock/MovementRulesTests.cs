using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests.Stock;

public sealed class MovementRulesTests
{
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Bin = Guid.NewGuid();
    private static readonly Guid Branch = Guid.NewGuid();

    [Theory]
    [InlineData(MovementKind.Receipt, null, BinKind.Shelf)]
    [InlineData(MovementKind.Receipt, null, BinKind.Incoming)]
    [InlineData(MovementKind.OpeningBalance, null, BinKind.Shelf)]
    [InlineData(MovementKind.Sale, BinKind.Shelf, null)]
    [InlineData(MovementKind.Sale, BinKind.Incoming, null)]
    [InlineData(MovementKind.InternalUse, BinKind.Shelf, null)]
    [InlineData(MovementKind.Waste, BinKind.Damaged, null)]
    [InlineData(MovementKind.Waste, BinKind.Incoming, null)]
    [InlineData(MovementKind.Move, BinKind.Shelf, BinKind.Shelf)]
    [InlineData(MovementKind.Move, BinKind.Incoming, BinKind.Shelf)]
    [InlineData(MovementKind.Correction, BinKind.Shelf, BinKind.Incoming)]
    [InlineData(MovementKind.MarkDamaged, BinKind.Shelf, BinKind.Damaged)]
    [InlineData(MovementKind.RestoreFromDamaged, BinKind.Damaged, BinKind.Shelf)]
    [InlineData(MovementKind.Reserve, BinKind.Shelf, BinKind.Reserved)]
    [InlineData(MovementKind.Unreserve, BinKind.Reserved, BinKind.Shelf)]
    [InlineData(MovementKind.Unreserve, BinKind.Outgoing, BinKind.Incoming)]
    [InlineData(MovementKind.Pick, BinKind.Shelf, BinKind.Outgoing)]
    [InlineData(MovementKind.Pick, BinKind.Incoming, BinKind.Outgoing)]
    [InlineData(MovementKind.Deliver, BinKind.Outgoing, null)]
    [InlineData(MovementKind.Deliver, BinKind.Reserved, null)]
    [InlineData(MovementKind.Deliver, BinKind.Shelf, null)]
    [InlineData(MovementKind.CountAdjustment, BinKind.Shelf, null)]
    [InlineData(MovementKind.CountAdjustment, null, BinKind.Shelf)]
    public void Allows_the_places_of_the_kind_matrix(MovementKind kind, BinKind? from, BinKind? to) =>
        Assert.Null(MovementRules.CheckPlaces(kind, from, to, sameBin: false));

    [Theory]
    [InlineData(MovementKind.Receipt, null, BinKind.Damaged)]
    [InlineData(MovementKind.Receipt, null, BinKind.Reserved)]
    [InlineData(MovementKind.OpeningBalance, null, BinKind.Incoming)]
    [InlineData(MovementKind.Sale, BinKind.Damaged, null)]
    [InlineData(MovementKind.Sale, BinKind.Reserved, null)]
    [InlineData(MovementKind.Move, BinKind.Shelf, BinKind.Damaged)]
    [InlineData(MovementKind.Move, BinKind.Reserved, BinKind.Shelf)]
    [InlineData(MovementKind.MarkDamaged, BinKind.Damaged, BinKind.Damaged)]
    [InlineData(MovementKind.RestoreFromDamaged, BinKind.Shelf, BinKind.Shelf)]
    [InlineData(MovementKind.Reserve, BinKind.Shelf, BinKind.Outgoing)]
    [InlineData(MovementKind.Unreserve, BinKind.Shelf, BinKind.Shelf)]
    [InlineData(MovementKind.Pick, BinKind.Reserved, BinKind.Outgoing)]
    [InlineData(MovementKind.Pick, BinKind.Damaged, BinKind.Outgoing)]
    [InlineData(MovementKind.Pick, BinKind.Shelf, BinKind.Reserved)]
    [InlineData(MovementKind.Pick, BinKind.Shelf, BinKind.Shelf)]
    [InlineData(MovementKind.Sale, BinKind.Outgoing, null)]
    [InlineData(MovementKind.Move, BinKind.Outgoing, BinKind.Shelf)]
    [InlineData(MovementKind.Deliver, BinKind.InTransit, null)]
    [InlineData(MovementKind.CountAdjustment, BinKind.Incoming, null)]
    [InlineData(MovementKind.Waste, BinKind.InTransit, null)]
    public void Refuses_places_outside_the_kind_matrix(MovementKind kind, BinKind? from, BinKind? to) =>
        Assert.NotNull(MovementRules.CheckPlaces(kind, from, to, sameBin: false));

    [Theory]
    [InlineData(BinKind.Incoming, null, true)]
    [InlineData(BinKind.Damaged, null, true)]
    [InlineData(null, BinKind.Incoming, true)]
    [InlineData(null, BinKind.Damaged, true)]
    [InlineData(BinKind.Shelf, null, true)]
    [InlineData(BinKind.Outgoing, null, false)]
    [InlineData(null, BinKind.Reserved, false)]
    [InlineData(null, BinKind.InTransit, false)]
    public void The_difference_of_a_count_passes_the_places_that_are_counted(BinKind? from, BinKind? to, bool allowed) =>
        Assert.Equal(allowed, MovementRules.CheckPlaces(MovementKind.CountAdjustment, from, to, sameBin: false, ofCount: true) is null);

    [Theory]
    [InlineData(MovementKind.OpeningBalance, null, BinKind.Incoming)]
    [InlineData(MovementKind.Receipt, null, BinKind.Damaged)]
    [InlineData(MovementKind.Sale, BinKind.Damaged, null)]
    public void A_count_opens_no_place_for_another_kind(MovementKind kind, BinKind? from, BinKind? to) =>
        Assert.NotNull(MovementRules.CheckPlaces(kind, from, to, sameBin: false, ofCount: true));

    [Theory]
    [InlineData(null, BinKind.Incoming)]
    [InlineData(null, BinKind.Damaged)]
    [InlineData(BinKind.Damaged, null)]
    public void Without_a_count_an_adjustment_stays_on_the_shelves(BinKind? from, BinKind? to) =>
        Assert.NotNull(MovementRules.CheckPlaces(MovementKind.CountAdjustment, from, to, sameBin: false));

    [Fact]
    public void A_condition_change_stays_in_the_same_bin()
    {
        Assert.Null(MovementRules.CheckPlaces(MovementKind.ConditionChange, BinKind.Shelf, BinKind.Shelf, sameBin: true));
        Assert.NotNull(MovementRules.CheckPlaces(MovementKind.ConditionChange, BinKind.Shelf, BinKind.Shelf, sameBin: false));
        Assert.Null(MovementRules.CheckPlaces(MovementKind.ConditionChange, BinKind.Damaged, BinKind.Damaged, sameBin: true));
    }

    [Fact]
    public void A_move_to_the_same_bin_is_refused() =>
        Assert.NotNull(MovementRules.CheckPlaces(MovementKind.Move, BinKind.Shelf, BinKind.Shelf, sameBin: true));

    [Theory]
    [InlineData(BinKind.Reserved)]
    [InlineData(BinKind.Outgoing)]
    [InlineData(BinKind.InTransit)]
    public void The_document_areas_need_a_document(BinKind kind)
    {
        Assert.NotNull(MovementRules.CheckDocument(MovementKind.Move, kind, DocumentRef.None));
        Assert.Null(MovementRules.CheckDocument(MovementKind.Move, kind, new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())));
    }

    [Theory]
    [InlineData(BinKind.Shelf)]
    [InlineData(BinKind.Incoming)]
    [InlineData(BinKind.Damaged)]
    public void Shelves_and_the_other_areas_take_no_document(BinKind kind)
    {
        Assert.Null(MovementRules.CheckDocument(MovementKind.Move, kind, DocumentRef.None));
        Assert.NotNull(MovementRules.CheckDocument(MovementKind.Move, kind, new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())));
    }

    [Theory]
    [InlineData(MovementKind.Waste)]
    [InlineData(MovementKind.Correction)]
    [InlineData(MovementKind.CountAdjustment)]
    public void Some_kinds_need_a_reason(MovementKind kind)
    {
        var line = kind == MovementKind.CountAdjustment ? Out(1) with { To = null } : kind == MovementKind.Waste ? Out(1) : Move(1);

        var failure = MovementRules.CheckShape(new PostingRequest(kind, [line]));

        Assert.Equal("reason", failure?.Field);
        Assert.Null(MovementRules.CheckShape(new PostingRequest(kind, [line], Reason: "Yanlış raf")));
    }

    [Fact]
    public void A_reversal_cannot_be_posted_directly() =>
        Assert.Equal("kind", MovementRules.CheckShape(new PostingRequest(MovementKind.Reversal, [Out(1)]))?.Field);

    [Fact]
    public void An_unknown_kind_is_refused() =>
        Assert.Equal("kind", MovementRules.CheckShape(new PostingRequest((MovementKind)99, [Out(1)]))?.Field);

    [Fact]
    public void A_posting_has_one_to_two_thousand_lines()
    {
        Assert.Equal("lines", MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, []))?.Field);
        Assert.Equal("lines", MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [.. Enumerable.Repeat(Out(1), 2001)]))?.Field);
        Assert.Null(MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [.. Enumerable.Repeat(Out(1), 2000)])));
    }

    [Fact]
    public void Taking_back_a_reservation_without_its_bin_needs_the_document()
    {
        var bare = MovementRules.CheckShape(new PostingRequest(
            MovementKind.Unreserve, [new PostingLine(Product, 1, From: new StockSource(Branch), To: new StockTarget(Bin))]));
        var named = MovementRules.CheckShape(new PostingRequest(
            MovementKind.Unreserve,
            [new PostingLine(Product, 1, From: new StockSource(Branch, Document: new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())), To: new StockTarget(Bin))]));
        var deliver = MovementRules.CheckShape(new PostingRequest(MovementKind.Deliver, [new PostingLine(Product, 1, From: new StockSource(Branch))]));

        Assert.Equal(("lines[0].from", MovementRules.DocumentRequiredMessage), (bare?.Field, bare?.Message));
        Assert.Null(named);
        Assert.Null(deliver);
    }

    [Fact]
    public void An_entry_has_a_target_and_no_source()
    {
        Assert.Null(MovementRules.CheckShape(new PostingRequest(MovementKind.Receipt, [In(1)])));
        var both = MovementRules.CheckShape(new PostingRequest(MovementKind.Receipt, [In(1) with { From = new StockSource(Branch) }]));
        var none = MovementRules.CheckShape(new PostingRequest(MovementKind.Receipt, [In(1) with { To = null }]));

        Assert.Equal("lines[0].from", both?.Field);
        Assert.Equal("lines[0].to", none?.Field);
    }

    [Fact]
    public void An_exit_has_a_source_and_no_target()
    {
        var withTarget = MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1) with { To = new StockTarget(Bin) }]));
        var withoutSource = MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1) with { From = null }]));
        var withoutPlace = MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1) with { From = new StockSource() }]));

        Assert.Equal("lines[0].to", withTarget?.Field);
        Assert.Equal("lines[0].from", withoutSource?.Field);
        Assert.Equal("lines[0].from", withoutPlace?.Field);
    }

    [Fact]
    public void A_condition_change_without_a_source_bin_works_on_its_target_bin()
    {
        var change = new PostingRequest(MovementKind.ConditionChange, [new PostingLine(Guid.NewGuid(), 1, From: new StockSource(), To: new StockTarget(Bin))]);

        Assert.Null(MovementRules.CheckShape(change));
    }

    [Fact]
    public void A_count_adjustment_goes_one_way()
    {
        var both = MovementRules.CheckShape(new PostingRequest(MovementKind.CountAdjustment, [Move(1)], Reason: "Sayım"));

        Assert.Equal("lines[0].to", both?.Field);
        Assert.Null(MovementRules.CheckShape(new PostingRequest(MovementKind.CountAdjustment, [In(1)], Reason: "Sayım")));
    }

    [Fact]
    public void Only_goods_that_come_in_carry_a_batch()
    {
        var failure = MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1) with { Batch = new NewBatch() }]));

        Assert.Equal("lines[0].batch", failure?.Field);
    }

    [Theory]
    [InlineData(MovementKind.Receipt, true)]
    [InlineData(MovementKind.OpeningBalance, true)]
    [InlineData(MovementKind.Sale, true)]
    [InlineData(MovementKind.Deliver, true)]
    [InlineData(MovementKind.InternalUse, true)]
    [InlineData(MovementKind.Move, false)]
    [InlineData(MovementKind.Pick, false)]
    [InlineData(MovementKind.Waste, false)]
    public void Only_entries_and_sales_carry_a_price(MovementKind kind, bool allowed)
    {
        var line = (kind is MovementKind.Receipt or MovementKind.OpeningBalance ? In(1) : kind is MovementKind.Move or MovementKind.Pick ? Move(1) : Out(1))
            with { Price = new LinePrice(10m) };

        var failure = MovementRules.CheckShape(new PostingRequest(
            kind, [line], Reason: "x", Document: kind == MovementKind.OpeningBalance ? new DocumentRef(DocumentKind.OpeningImport, Guid.NewGuid()) : default));

        Assert.Equal(allowed, failure is null);
    }

    [Fact]
    public void An_opening_balance_is_tied_to_its_import()
    {
        Assert.Equal("document", MovementRules.CheckShape(new PostingRequest(MovementKind.OpeningBalance, [In(1)]))?.Field);
        Assert.Null(MovementRules.CheckShape(new PostingRequest(
            MovementKind.OpeningBalance, [In(1)], Document: new DocumentRef(DocumentKind.OpeningImport, Guid.NewGuid()))));
    }

    [Fact]
    public void The_key_reason_and_note_have_limits()
    {
        Assert.Equal("idempotencyKey", MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1)], new string('k', 65)))?.Field);
        Assert.Equal("reason", MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1)], Reason: new string('r', 201)))?.Field);
        Assert.Equal("note", MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1)], Note: new string('n', 501)))?.Field);
    }

    [Fact]
    public void Quantities_follow_the_quantity_rules() =>
        Assert.Equal("lines[0].quantity", MovementRules.CheckShape(new PostingRequest(MovementKind.Sale, [Out(1.2345m)]))?.Field);

    [Fact]
    public void Only_entries_count_surpluses_and_openings_create_stock()
    {
        Assert.True(MovementRules.CreatesStock(MovementKind.Receipt, In(1)));
        Assert.True(MovementRules.CreatesStock(MovementKind.OpeningBalance, In(1)));
        Assert.True(MovementRules.CreatesStock(MovementKind.CountAdjustment, In(1)));
        Assert.False(MovementRules.CreatesStock(MovementKind.CountAdjustment, Out(1)));
        Assert.False(MovementRules.CreatesStock(MovementKind.Move, Move(1)));
        Assert.False(MovementRules.CreatesStock(MovementKind.Sale, Out(1)));
    }

    [Fact]
    public void The_smart_pick_looks_at_shelves_and_incoming_unless_the_kind_takes_only_an_area()
    {
        Assert.Equal([BinKind.Shelf, BinKind.Incoming], MovementRules.AutoSourceKinds(MovementKind.Sale, DocumentRef.None));
        Assert.Equal([BinKind.Shelf, BinKind.Incoming], MovementRules.AutoSourceKinds(MovementKind.Waste, DocumentRef.None));
        Assert.Equal([BinKind.Damaged], MovementRules.AutoSourceKinds(MovementKind.RestoreFromDamaged, DocumentRef.None));
        Assert.Equal([BinKind.Shelf, BinKind.Incoming], MovementRules.AutoSourceKinds(MovementKind.Pick, DocumentRef.None));
        // Under its document a delivery or a return empties both areas of the order (T2-04, K12).
        Assert.Equal([BinKind.Outgoing, BinKind.Reserved], MovementRules.AutoSourceKinds(MovementKind.Deliver, new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())));
        Assert.Equal([BinKind.Outgoing, BinKind.Reserved], MovementRules.AutoSourceKinds(MovementKind.Unreserve, new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())));
    }

    [Theory]
    [InlineData(MovementKind.GoodsReceipt, null, BinKind.Incoming)]
    [InlineData(MovementKind.GoodsReceipt, null, BinKind.Damaged)]
    [InlineData(MovementKind.ReceiptRelease, BinKind.Damaged, BinKind.Incoming)]
    [InlineData(MovementKind.ReceiptRelease, BinKind.Damaged, BinKind.Damaged)]
    [InlineData(MovementKind.SupplierReturn, BinKind.Damaged, null)]
    public void The_goods_receipt_kinds_have_their_places(MovementKind kind, BinKind? from, BinKind? to) =>
        Assert.Null(MovementRules.CheckPlaces(kind, from, to, sameBin: from == to));

    [Theory]
    [InlineData(MovementKind.GoodsReceipt, null, BinKind.Shelf)]
    [InlineData(MovementKind.GoodsReceipt, null, BinKind.Reserved)]
    [InlineData(MovementKind.ReceiptRelease, BinKind.Incoming, BinKind.Shelf)]
    [InlineData(MovementKind.ReceiptRelease, BinKind.Damaged, BinKind.Shelf)]
    [InlineData(MovementKind.SupplierReturn, BinKind.Shelf, null)]
    [InlineData(MovementKind.SupplierReturn, BinKind.Incoming, null)]
    public void The_goods_receipt_kinds_refuse_other_places(MovementKind kind, BinKind? from, BinKind? to) =>
        Assert.NotNull(MovementRules.CheckPlaces(kind, from, to, sameBin: false));

    [Fact]
    public void Only_the_goods_receipt_kinds_tie_goods_in_Hasarli_to_their_receipt()
    {
        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());

        Assert.Null(MovementRules.CheckDocument(MovementKind.GoodsReceipt, BinKind.Damaged, receipt));
        Assert.NotNull(MovementRules.CheckDocument(MovementKind.GoodsReceipt, BinKind.Damaged, DocumentRef.None));
        Assert.NotNull(MovementRules.CheckDocument(MovementKind.GoodsReceipt, BinKind.Incoming, receipt));
        Assert.Null(MovementRules.CheckDocument(MovementKind.ReceiptRelease, BinKind.Damaged, receipt));
        Assert.Null(MovementRules.CheckDocument(MovementKind.SupplierReturn, BinKind.Damaged, receipt));
        Assert.NotNull(MovementRules.CheckDocument(MovementKind.ReceiptRelease, BinKind.Incoming, receipt));
        Assert.NotNull(MovementRules.CheckDocument(MovementKind.GoodsReceipt, BinKind.Damaged, new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())));
        foreach (var other in new[] { MovementKind.Waste, MovementKind.RestoreFromDamaged, MovementKind.ConditionChange, MovementKind.MarkDamaged })
        {
            Assert.NotNull(MovementRules.CheckDocument(other, BinKind.Damaged, receipt));
        }
    }

    [Fact]
    public void Held_goods_are_picked_only_by_the_receipt_kinds_that_name_the_receipt()
    {
        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());

        Assert.Equal([BinKind.Damaged], MovementRules.AutoSourceKinds(MovementKind.ReceiptRelease, receipt));
        Assert.Equal([BinKind.Damaged], MovementRules.AutoSourceKinds(MovementKind.SupplierReturn, receipt));
        Assert.Empty(MovementRules.AutoSourceKinds(MovementKind.Waste, receipt));
        Assert.Empty(MovementRules.AutoSourceKinds(MovementKind.RestoreFromDamaged, receipt));
    }

    [Fact]
    public void A_goods_receipt_brings_stock_at_a_cost_and_its_decisions_take_no_price()
    {
        Assert.True(MovementRules.CreatesStock(MovementKind.GoodsReceipt, In(1)));
        Assert.True(MovementRules.PriceIsCost(MovementKind.GoodsReceipt));
        Assert.True(MovementRules.TakesPrice(MovementKind.GoodsReceipt));
        Assert.False(MovementRules.TakesPrice(MovementKind.ReceiptRelease));
        Assert.False(MovementRules.TakesPrice(MovementKind.SupplierReturn));
        Assert.False(MovementRules.CreatesStock(MovementKind.ReceiptRelease, Move(1)));
    }

    [Theory]
    [InlineData(MovementKind.GoodsReceipt)]
    [InlineData(MovementKind.ReceiptRelease)]
    [InlineData(MovementKind.SupplierReturn)]
    public void The_goods_receipt_kinds_name_their_receipt(MovementKind kind)
    {
        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
        var held = new StockSource(BinId: Bin, Document: receipt);
        var line = kind == MovementKind.GoodsReceipt ? In(1) with { Batch = new NewBatch(SupplierId: Guid.NewGuid()) }
            : kind == MovementKind.ReceiptRelease ? Move(1) with { From = held } : Out(1) with { From = held };

        Assert.Equal("document", MovementRules.CheckShape(new PostingRequest(kind, [line]))!.Field);
        Assert.Equal("document", MovementRules.CheckShape(new PostingRequest(kind, [line], Document: new DocumentRef(DocumentKind.Reservation, receipt.Id)))!.Field);
        Assert.Null(MovementRules.CheckShape(new PostingRequest(kind, [line], Document: receipt)));
    }

    [Fact]
    public void A_decision_takes_the_goods_held_under_its_own_receipt_and_releases_them_without_it()
    {
        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
        var other = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
        var release = Move(1) with { From = new StockSource(BinId: Bin, Document: receipt) };

        Assert.Equal("lines[0].from", MovementRules.CheckShape(new PostingRequest(MovementKind.ReceiptRelease, [Move(1)], Document: receipt))!.Field);
        Assert.Equal("lines[0].from", MovementRules.CheckShape(new PostingRequest(MovementKind.SupplierReturn,
            [Out(1) with { From = new StockSource(BinId: Bin, Document: other) }], Document: receipt))!.Field);
        Assert.Equal("lines[0].to", MovementRules.CheckShape(new PostingRequest(MovementKind.ReceiptRelease,
            [release with { To = new StockTarget(Guid.NewGuid(), Document: receipt) }], Document: receipt))!.Field);
        Assert.Equal("lines[0].to", MovementRules.CheckShape(new PostingRequest(MovementKind.GoodsReceipt,
            [In(1) with { To = new StockTarget(Bin, Document: other) }], Document: receipt))!.Field);
        Assert.Null(MovementRules.CheckShape(new PostingRequest(MovementKind.GoodsReceipt,
            [In(1) with { To = new StockTarget(Bin, Document: receipt) }], Document: receipt)));
    }

    [Theory]
    [InlineData(MovementKind.TransferDispatch, BinKind.Outgoing, BinKind.InTransit, true)]
    [InlineData(MovementKind.TransferDispatch, BinKind.Shelf, BinKind.InTransit, true)] // surplus goods, K18
    [InlineData(MovementKind.TransferDispatch, BinKind.Incoming, BinKind.InTransit, true)]
    [InlineData(MovementKind.TransferDispatch, BinKind.Damaged, BinKind.InTransit, false)]
    [InlineData(MovementKind.TransferDispatch, BinKind.Reserved, BinKind.InTransit, false)]
    [InlineData(MovementKind.TransferDispatch, BinKind.Outgoing, BinKind.Incoming, false)]
    [InlineData(MovementKind.TransferReceipt, BinKind.InTransit, BinKind.Incoming, true)]
    [InlineData(MovementKind.TransferReceipt, BinKind.InTransit, BinKind.Shelf, false)]
    [InlineData(MovementKind.TransferReceipt, BinKind.InTransit, BinKind.Outgoing, true)] // for the order it is bound to, T2-08
    [InlineData(MovementKind.TransferReceipt, BinKind.InTransit, BinKind.Reserved, false)]
    [InlineData(MovementKind.TransferReceipt, BinKind.Outgoing, BinKind.Incoming, false)]
    [InlineData(MovementKind.TransferReturn, BinKind.InTransit, BinKind.Shelf, true)]
    [InlineData(MovementKind.TransferReturn, BinKind.InTransit, BinKind.Incoming, true)]
    [InlineData(MovementKind.TransferReturn, BinKind.InTransit, BinKind.Damaged, false)]
    [InlineData(MovementKind.TransferReturn, BinKind.Outgoing, BinKind.Shelf, false)]
    [InlineData(MovementKind.TransferLoss, BinKind.InTransit, null, true)]
    [InlineData(MovementKind.TransferLoss, BinKind.Outgoing, null, false)]
    [InlineData(MovementKind.TransferLoss, BinKind.InTransit, BinKind.Shelf, false)]
    public void The_transfer_kinds_have_their_places(MovementKind kind, BinKind from, BinKind? to, bool allowed) =>
        Assert.Equal(allowed, MovementRules.CheckPlaces(kind, from, to, sameBin: false) is null);

    [Fact]
    public void Only_the_receipt_of_a_transfer_touches_two_locations()
    {
        Assert.Equal([MovementKind.TransferReceipt], Enum.GetValues<MovementKind>().Where(MovementRules.CrossesBranches));
        Assert.Equal((20, 21), ((int)MovementKind.TransferDispatch, (int)MovementKind.TransferReceipt));
        Assert.Equal([BinKind.Outgoing], MovementRules.AutoSourceKinds(MovementKind.TransferDispatch, Transfer()));
        Assert.Equal([BinKind.Shelf, BinKind.Incoming], MovementRules.AutoSourceKinds(MovementKind.TransferDispatch, DocumentRef.None));
        Assert.Equal([BinKind.InTransit], MovementRules.AutoSourceKinds(MovementKind.TransferReceipt, Transfer()));
    }

    /// <summary>T2-06, K17: what did not arrive stayed or is lost; the numbers are in the ledger, and neither is written without a reason.</summary>
    [Theory]
    [InlineData(MovementKind.TransferReturn, 22, "Transfer: gönderende kalan")]
    [InlineData(MovementKind.TransferLoss, 23, "Transfer kaybı")]
    public void A_decision_on_goods_that_did_not_arrive_says_why(MovementKind kind, int number, string name)
    {
        var transfer = Transfer();

        Assert.Equal((number, name), ((int)kind, MovementTexts.KindName(kind)));
        Assert.Equal([BinKind.InTransit], MovementRules.AutoSourceKinds(kind, transfer));
        Assert.Equal("reason", MovementRules.CheckShape(new PostingRequest(kind, [Moved(kind, transfer)], Document: transfer))?.Field);
        Assert.Equal("reason", MovementRules.CheckShape(new PostingRequest(kind, [Moved(kind, transfer)], Reason: "  ", Document: transfer))?.Field);
    }

    [Theory]
    [InlineData(MovementKind.TransferDispatch)]
    [InlineData(MovementKind.TransferReceipt)]
    [InlineData(MovementKind.TransferReturn)]
    [InlineData(MovementKind.TransferLoss)]
    public void The_transfer_kinds_name_their_transfer_on_every_document_side_and_take_no_price(MovementKind kind)
    {
        var transfer = Transfer();
        var line = Moved(kind, transfer);

        Assert.Null(MovementRules.CheckShape(new PostingRequest(kind, [line], Reason: "Deneme", Document: transfer)));
        Assert.Equal(("document", MovementRules.TransferRequiredMessage), Refused(kind, line, DocumentRef.None));
        Assert.Equal(("document", MovementRules.TransferRequiredMessage), Refused(kind, line, new DocumentRef(DocumentKind.CustomerOrder, transfer.Id)));
        Assert.Equal(("document", MovementRules.TransferRequiredMessage), Refused(kind, line, new DocumentRef(DocumentKind.Transfer, Guid.Empty)));
        Assert.Equal(("lines[0].from", MovementRules.OwnTransferMessage), Refused(kind, line with { From = line.From! with { Document = Transfer() } }, transfer));
        Assert.Equal("lines[0].price", MovementRules.CheckShape(new PostingRequest(kind, [line with { Price = new LinePrice(1) }], Reason: "Deneme", Document: transfer))?.Field);
        if (kind == MovementKind.TransferDispatch)
        {
            Assert.Equal(("lines[0].to", MovementRules.OwnTransferMessage), Refused(kind, line with { To = line.To! with { Document = Transfer() } }, transfer));
            // Surplus goods come from a shelf, under no document yet (K18).
            Assert.Null(MovementRules.CheckShape(new PostingRequest(kind, [line with { From = line.From! with { Document = DocumentRef.None } }], Document: transfer)));
        }
        else
        {
            Assert.Equal(("lines[0].from", MovementRules.OwnTransferMessage), Refused(kind, line with { From = line.From! with { Document = DocumentRef.None } }, transfer));
        }
    }

    [Fact]
    public void A_transfer_is_picked_put_back_sent_and_taken_over_and_nothing_else_carries_it()
    {
        var transfer = Transfer();
        MovementKind[] taking =
            [MovementKind.Unreserve, MovementKind.Pick, MovementKind.TransferDispatch, MovementKind.TransferReceipt, MovementKind.TransferReturn, MovementKind.TransferLoss];
        foreach (var kind in Enum.GetValues<MovementKind>().Except([MovementKind.Reversal, MovementKind.OpeningBalance]).Where(k => !MovementRules.IsReceiptKind(k)))
        {
            var line = Moved(kind, transfer);
            var failure = MovementRules.CheckShape(new PostingRequest(kind, [line], Reason: "Deneme", Document: transfer));
            var onLine = MovementRules.CheckShape(new PostingRequest(kind, [line], Reason: "Deneme"));

            if (taking.Contains(kind))
            {
                Assert.Null(failure);
                // Goods under a transfer never move in the name of nothing, or of another document.
                Assert.Equal(("document", MovementRules.TransferRequiredMessage), (onLine?.Field, onLine?.Message));
            }
            else
            {
                Assert.Equal(("document", MovementRules.NotForTransferMessage), (failure?.Field, failure?.Message));
                if (line.From?.Document == transfer || line.To?.Document == transfer)
                {
                    Assert.Equal(("document", MovementRules.NotForTransferMessage), (onLine?.Field, onLine?.Message));
                }
            }
        }
    }

    [Fact]
    public void A_picking_and_a_return_of_a_transfer_name_that_transfer_on_the_goods()
    {
        var transfer = Transfer();

        Assert.Equal(("lines[0].to", MovementRules.OwnTransferMessage),
            Refused(MovementKind.Pick, Move(1) with { To = new StockTarget(Guid.NewGuid(), Document: new DocumentRef(DocumentKind.CustomerOrder, Guid.NewGuid())) }, transfer));
        Assert.Equal(("lines[0].from", MovementRules.OwnTransferMessage),
            Refused(MovementKind.Unreserve, Move(1) with { From = new StockSource(BinId: Bin, Document: Transfer()) }, transfer));
    }

    [Fact]
    public void The_transfer_screen_corrects_what_left_arrived_or_went_back_and_a_picking_is_undone_like_any_other()
    {
        Assert.Equal([MovementKind.TransferDispatch, MovementKind.TransferReceipt, MovementKind.TransferReturn, MovementKind.TransferLoss],
            Enum.GetValues<MovementKind>().Where(k => MovementTexts.IsCorrectedByTransfer(k, DocumentKind.CustomerOrder)));
        Assert.Equal([MovementKind.Unreserve, MovementKind.TransferDispatch, MovementKind.TransferReceipt, MovementKind.TransferReturn, MovementKind.TransferLoss],
            Enum.GetValues<MovementKind>().Where(k => MovementTexts.IsCorrectedByTransfer(k, DocumentKind.Transfer)));
        Assert.Equal(("Araç çıktı", "Transfer teslim alma"),
            (MovementTexts.KindName(MovementKind.TransferDispatch), MovementTexts.KindName(MovementKind.TransferReceipt)));
    }

    private static DocumentRef Transfer() => new(DocumentKind.Transfer, Guid.NewGuid());

    /// <summary>A line of the kind whose every side that may carry the transfer carries it.</summary>
    private static PostingLine Moved(MovementKind kind, DocumentRef transfer)
    {
        DocumentRef On(IReadOnlyList<BinKind> kinds) => kinds.Any(MovementRules.HoldsDocuments) ? transfer : default;
        var (sources, targets) = (MovementRules.SourceKinds(kind), MovementRules.TargetKinds(kind));
        return new PostingLine(
            Product, 1,
            From: sources.Count == 0 || kind == MovementKind.CountAdjustment ? null : new StockSource(BinId: Bin, Document: On(sources)),
            To: targets.Count == 0 ? null : new StockTarget(Guid.NewGuid(), Document: On(targets)));
    }

    private static (string?, string?) Refused(MovementKind kind, PostingLine line, DocumentRef document)
    {
        var failure = MovementRules.CheckShape(new PostingRequest(kind, [line], Reason: "Deneme", Document: document));
        return (failure?.Field, failure?.Message);
    }

    [Fact]
    public void The_engine_takes_the_purchase_price_rule_from_the_reports_one_list()
    {
        // K13: one rule (MovementTexts.PriceIsPurchase); the engine's cost rule is that rule for every kind.
        Assert.All(Enum.GetValues<MovementKind>(), kind => Assert.Equal(MovementTexts.PriceIsPurchase(kind), MovementRules.PriceIsCost(kind)));
    }

    private static PostingLine In(decimal quantity) => new(Product, quantity, To: new StockTarget(Bin));

    private static PostingLine Out(decimal quantity) => new(Product, quantity, From: new StockSource(BinId: Bin));

    private static PostingLine Move(decimal quantity) => new(Product, quantity, From: new StockSource(BinId: Bin), To: new StockTarget(Guid.NewGuid()));
}
