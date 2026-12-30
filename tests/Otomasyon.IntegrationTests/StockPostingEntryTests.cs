using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Goods coming in (issue 10): the balance and the ledger, batches that match instead of piling up, the storage
/// condition an entry gets, lots, units, and what a card or a date may refuse.
/// </summary>
public sealed class StockPostingEntryTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01", "A-02");

    [Fact]
    public async Task An_entry_writes_the_balance_and_the_ledger()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        var posted = await world.ReceiveAsync(product.Id, "A-01", 5);

        var quant = Assert.Single(await world.QuantsAsync(product.Id));
        Assert.Equal((world.Bin("A-01").Id, 5m, world.Boxed), (quant.BinId, quant.Quantity, quant.ConditionId));
        Assert.Equal(world.Branch.Id, quant.BranchId);
        var movement = await world.MovementAsync(posted.MovementId);
        Assert.Equal((MovementKind.Receipt, world.AdminId), (movement.Kind, movement.CreatedBy));
        var line = Assert.Single(movement.Lines);
        Assert.Equal((5m, (Guid?)world.Bin("A-01").Id, (Guid?)null, quant.BatchId), (line.Quantity, line.ToBinId, line.FromBinId, line.BatchId));
        Assert.Equal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime),
            (await world.BatchAsync(quant.BatchId)).ReceiptDate);
    }

    [Fact]
    public async Task Two_entries_of_the_same_goods_make_one_balance_AA07()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync("AA07");
        var date = new DateOnly(2026, 11, 2);

        await world.ReceiveAsync(product.Id, "A-01", 2, date);
        await world.ReceiveAsync(product.Id, "A-01", 16, date);

        var quant = Assert.Single(await world.QuantsAsync(product.Id));
        Assert.Equal(18m, quant.Quantity);
        Assert.Equal(2, (await world.LinesAsync(product.Id)).Count);
    }

    [Fact]
    public async Task Two_lines_of_one_entry_on_the_same_date_make_one_batch_GG01()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync("GG01");
        var date = new DateOnly(2026, 11, 3);
        var target = new StockTarget(world.Bin("A-01").Id);

        var posted = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
        [
            new PostingLine(product.Id, 8, To: target, Batch: world.Bought(date)),
            new PostingLine(product.Id, 12, To: target, Batch: world.Bought(date)),
        ]));

        var quant = Assert.Single(await world.QuantsAsync(product.Id));
        Assert.Equal(20m, quant.Quantity);
        Assert.Equal(2, posted.Lines.Count);
        Assert.All(posted.Lines, l => Assert.Equal(quant.BatchId, l.BatchId));
    }

    [Fact]
    public async Task Entries_on_different_dates_keep_separate_batches()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        await world.ReceiveAsync(product.Id, "A-01", 2, new DateOnly(2026, 10, 1));
        await world.ReceiveAsync(product.Id, "A-01", 3, new DateOnly(2026, 10, 2));

        var quants = await world.QuantsAsync(product.Id);
        Assert.Equal(2, quants.Select(q => q.BatchId).Distinct().Count());
        Assert.Equal(5m, quants.Sum(q => q.Quantity));
    }

    [Fact]
    public async Task An_untracked_category_gets_Unspecified_and_refuses_another_condition()
    {
        var world = await WorldAsync();
        var grease = await world.GreaseAsync();

        await world.ReceiveAsync(grease.Id, "A-01", 4);
        var refused = await world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(grease.Id, 1, To: new StockTarget(world.Bin("A-01").Id, world.Open), Batch: world.Bought())]));

        Assert.Equal(world.Unspecified, Assert.Single(await world.QuantsAsync(grease.Id)).ConditionId);
        Assert.Equal(PostingFailureCode.Invalid, refused.Failure!.Code);
        Assert.Equal("lines[0].conditionId", refused.Failure.Field);
        Assert.Equal(StorageConditionRules.UntrackedMessage, refused.Failure.Message);
    }

    [Fact]
    public async Task A_tracked_category_gets_the_default_or_the_condition_chosen()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        await world.ReceiveAsync(product.Id, "A-01", 4);
        await world.ReceiveAsync(product.Id, "A-01", 1, condition: world.Open);

        var quants = await world.QuantsAsync(product.Id);
        Assert.Equal(4m, quants.Single(q => q.ConditionId == world.Boxed).Quantity);
        Assert.Equal(1m, quants.Single(q => q.ConditionId == world.Open).Quantity);
    }

    [Fact]
    public async Task A_bearing_may_carry_a_lot_but_never_needs_one_and_a_belt_takes_none()
    {
        var world = await WorldAsync();
        var bearing = await world.BearingAsync();
        var lotTracked = await world.BearingAsync(tracking: TrackingType.Lot);
        var grease = await world.GreaseAsync();

        await world.ReceiveAsync(bearing.Id, "A-01", 2, lot: " l-42 ");
        await world.ReceiveAsync(bearing.Id, "A-01", 3);
        await world.ReceiveAsync(lotTracked.Id, "A-01", 1);
        var refused = await world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(grease.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought(lot: "L-1"))]));

        var lots = new List<string?>();
        foreach (var quant in await world.QuantsAsync(bearing.Id))
        {
            lots.Add((await world.BatchAsync(quant.BatchId)).LotNo);
        }

        Assert.Equal(["L-42", null], lots.OrderBy(l => l is null));
        Assert.Single(await world.QuantsAsync(lotTracked.Id));
        Assert.Equal("lines[0].lotNo", refused.Failure!.Field);
    }

    [Fact]
    public async Task A_serial_tracked_card_takes_no_stock()
    {
        var world = await WorldAsync();
        var serial = await world.BearingAsync(tracking: TrackingType.Serial);

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(serial.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));

        Assert.Equal((PostingFailureCode.Invalid, StockPosting.SerialMessage), (outcome.Failure!.Code, outcome.Failure.Message));
        Assert.Empty(await world.QuantsAsync(serial.Id));
    }

    [Fact]
    public async Task A_passive_card_takes_no_new_stock_but_its_leftover_can_go_out()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var request = new SaveProductRequest(
            product.CategoryId, null, product.BrandId, product.Designation, product.Name, product.UnitId, IsActive: false, RowVersion: product.RowVersion);
        using (var response = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var entry = await world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));
        var sale = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, branchId: world.Branch.Id)]));
        var move = await world.PostAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));

        Assert.Equal(StockPosting.PassiveCardMessage, entry.Failure!.Message);
        Assert.True(sale.Succeeded, sale.Failure?.Message);
        Assert.True(move.Succeeded, move.Failure?.Message);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-01"));
        Assert.Equal(1m, await world.QuantityAsync(product.Id, "A-02"));
    }

    [Fact]
    public async Task A_receipt_date_in_the_future_is_refused()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3)))]));

        Assert.Equal("lines[0].receiptDate", outcome.Failure!.Field);
    }

    [Fact]
    public async Task An_entry_in_boxes_is_counted_in_base_units_and_remembers_what_was_entered()
    {
        var world = await WorldAsync();
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);

        var posted = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 2, box.Id, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));

        Assert.Equal(24m, Assert.Single(await world.QuantsAsync(product.Id)).Quantity);
        var line = Assert.Single((await world.MovementAsync(posted.MovementId)).Lines);
        Assert.Equal((24m, (Guid?)box.Id, (decimal?)2m), (line.Quantity, line.EnteredUnitId, line.EnteredQuantity));
    }

    [Fact]
    public async Task Units_follow_the_fraction_flag_and_a_conversion_past_three_decimals_is_refused()
    {
        var world = await WorldAsync();
        var grams = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Gram"));
        var metreCard = await world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Grease.Id, null, world.Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, world.Metre.Id,
            Units: [new ProductUnit(grams.Id, 0.0005m)]));
        var pieceCard = await world.GreaseAsync();
        var target = new StockTarget(world.Bin("A-01").Id);

        await world.PostedAsync(new PostingRequest(MovementKind.Receipt, [new PostingLine(metreCard.Id, 2.5m, To: target, Batch: world.Bought())]));
        var whole = await world.PostAsync(new PostingRequest(MovementKind.Receipt, [new PostingLine(pieceCard.Id, 2.5m, To: target, Batch: world.Bought())]));
        var conversion = await world.PostAsync(new PostingRequest(MovementKind.Receipt, [new PostingLine(metreCard.Id, 1, grams.Id, To: target, Batch: world.Bought())]));
        var tooFine = await world.PostAsync(new PostingRequest(MovementKind.Receipt, [new PostingLine(metreCard.Id, 1.0001m, To: target, Batch: world.Bought())]));

        Assert.Equal(2.5m, Assert.Single(await world.QuantsAsync(metreCard.Id)).Quantity);
        Assert.Equal(StockQuantityRules.WholeMessage, whole.Failure!.Message);
        Assert.Equal(StockQuantityRules.ConversionMessage, conversion.Failure!.Message);
        Assert.Equal("lines[0].quantity", tooFine.Failure!.Field);
    }

    [Fact]
    public async Task A_cost_is_kept_only_with_the_cost_permission()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var date = new DateOnly(2026, 9, 1);
        PostingRequest Entry(decimal quantity) => new(MovementKind.Receipt,
            [new PostingLine(product.Id, quantity, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought(date), Price: new LinePrice(12.5m, "usd", 34.2m))]);

        var withCost = await world.PostedAsync(Entry(1));
        var withoutCost = await world.PostedAsync(Entry(2), new PostingActor(world.AdminId));

        var costed = await world.BatchAsync(withCost.Lines[0].BatchId);
        var plain = await world.BatchAsync(withoutCost.Lines[0].BatchId);
        Assert.Equal((12.5m, "USD", 34.2m), (costed.UnitCost!.Value, costed.CostCurrency, costed.CostRate!.Value));
        Assert.Equal(((decimal?)null, (string?)null), (plain.UnitCost, plain.CostCurrency));
        Assert.NotEqual(costed.Id, plain.Id);
        Assert.Null(Assert.Single((await world.MovementAsync(withoutCost.MovementId)).Lines).UnitPrice);
    }

    [Fact]
    public async Task A_sale_takes_the_first_supplier_s_goods_and_its_ledger_line_names_that_supplier()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var first = await world.Admin.CreatePartyAsync(isSupplier: true);
        var second = await world.Admin.CreatePartyAsync(isSupplier: true);
        var earlier = await world.ReceiveAsync(product.Id, "A-01", 3, new DateOnly(2026, 8, 1), supplier: first.Id);
        var later = await world.ReceiveAsync(product.Id, "A-01", 4, new DateOnly(2026, 8, 2), supplier: second.Id);

        var sale = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, world.Bin("A-01").Id)]));

        // Ledger line -> batch -> supplier: the sale drew on the earlier receipt only (FIFO), and that batch names its supplier.
        var line = Assert.Single((await world.MovementAsync(sale.MovementId)).Lines);
        var batch = await world.BatchAsync(line.BatchId);
        Assert.Equal(earlier.Lines[0].BatchId, line.BatchId);
        Assert.Equal((first.Id, new DateOnly(2026, 8, 1), 2m), (batch.SupplierId!.Value, batch.ReceiptDate, line.Quantity));
        var quants = await world.QuantsAsync(product.Id);
        Assert.Equal(1m, quants.Single(q => q.BatchId == earlier.Lines[0].BatchId).Quantity);
        Assert.Equal(4m, quants.Single(q => q.BatchId == later.Lines[0].BatchId).Quantity);
        Assert.Equal(second.Id, (await world.BatchAsync(later.Lines[0].BatchId)).SupplierId);
    }

    [Fact]
    public async Task A_receipt_names_its_supplier_but_an_opening_balance_need_not()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        var receipt = await world.PostAsync(new PostingRequest(
            MovementKind.Receipt, [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: new NewBatch(new DateOnly(2026, 8, 1)))]));
        var bare = await world.PostAsync(new PostingRequest(
            MovementKind.Receipt, [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id))]));
        var opening = await world.PostAsync(new PostingRequest(
            MovementKind.OpeningBalance,
            [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id))],
            Document: new DocumentRef(DocumentKind.OpeningImport, Guid.NewGuid())));

        Assert.Equal((PostingFailureCode.Invalid, "lines[0].supplierId", StockPosting.SupplierRequiredMessage), (receipt.Failure!.Code, receipt.Failure.Field, receipt.Failure.Message));
        Assert.Equal((PostingFailureCode.Invalid, "lines[0].supplierId"), (bare.Failure!.Code, bare.Failure.Field));
        Assert.True(opening.Succeeded, opening.Failure?.Message);
        Assert.Null((await world.BatchAsync(opening.Posted!.Lines[0].BatchId)).SupplierId);
    }

    [Fact]
    public async Task A_supplier_must_be_an_active_supplier()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: new NewBatch(SupplierId: customer.Id))]));

        Assert.Equal("lines[0].supplierId", outcome.Failure!.Field);
    }

    [Fact]
    public async Task A_cost_entered_per_box_is_kept_per_base_unit_on_the_batch()
    {
        var world = await WorldAsync();
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var date = new DateOnly(2026, 9, 2);
        var target = new StockTarget(world.Bin("A-01").Id);

        var boxes = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 2, box.Id, To: target, Batch: world.Bought(date), Price: new LinePrice(120m))]));
        var pieces = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 5, To: target, Batch: world.Bought(date), Price: new LinePrice(10m))]));
        var thirds = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 1, box.Id, To: target, Batch: world.Bought(date), Price: new LinePrice(100m))]));

        // K11: the batch holds base units, so its cost is per piece; the line keeps the price as entered (per box).
        var batch = await world.BatchAsync(boxes.Lines[0].BatchId);
        Assert.Equal(10m, batch.UnitCost);
        Assert.Equal(120m, Assert.Single((await world.MovementAsync(boxes.MovementId)).Lines).UnitPrice);
        Assert.Equal(boxes.Lines[0].BatchId, pieces.Lines[0].BatchId);
        Assert.Equal(8.33333333m, (await world.BatchAsync(thirds.Lines[0].BatchId)).UnitCost);
        Assert.Equal(29m, Assert.Single(await world.QuantsAsync(product.Id), q => q.BatchId == batch.Id).Quantity);
    }

    /// <summary>A card in millimetres bought by the metre: a kuruş a metre is a hundredth of a kuruş a millimetre, and still another cost.</summary>
    [Fact]
    public async Task Goods_bought_at_prices_a_kurus_apart_per_metre_keep_their_own_cost()
    {
        var world = await WorldAsync();
        var metre = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Metre"));
        var product = await world.BearingAsync(units: [new ProductUnit(metre.Id, 1000)]);
        var target = new StockTarget(world.Bin("A-01").Id);
        var date = new DateOnly(2026, 9, 3);

        var costs = new List<decimal?>();
        foreach (var price in new[] { 1.25m, 1.26m, 1.34m, 1.25m })
        {
            var bought = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
                [new PostingLine(product.Id, 100, metre.Id, To: target, Batch: world.Bought(date), Price: new LinePrice(price))]));
            costs.Add((await world.BatchAsync(bought.Lines[0].BatchId)).UnitCost);
        }

        Assert.Equal([0.00125m, 0.00126m, 0.00134m, 0.00125m], costs);
        Assert.Equal([100_000m, 100_000m, 200_000m], (await world.QuantsAsync(product.Id)).Select(q => q.Quantity).Order()); // the last joins the first
    }
}
