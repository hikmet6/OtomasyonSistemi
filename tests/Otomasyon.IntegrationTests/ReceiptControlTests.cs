using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Receiving;
using Otomasyon.Modules.Parties.Contracts;
using System.Net.Http.Json;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Finishing the control (T2-01, K5, K6): every line counted; sound goods up to the document into Gelenler, damaged goods
/// and the sound excess held in Hasarlı under the receipt, in one GoodsReceipt movement and one batch per line; the
/// discrepancies opened; the receipt closed when nothing differs; sent twice or at once it writes the stock once.
/// </summary>
public sealed class ReceiptControlTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<int> ReceiptMovementsAsync(Guid receiptId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements
            .CountAsync(m => m.DocumentKind == DocumentKind.GoodsReceipt && m.DocumentId == receiptId, Ct);
    }

    [Fact]
    public async Task Every_line_is_counted_before_the_control_and_a_receipt_needs_a_line()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var empty = await world.Admin.ReceiptWithAsync(world);
        var half = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 5, 5, 0), ReceiptTestData.Line(bearing.Id, 2, 2, conditionId: world.Open));
        var viewer = await world.OperatorAsync([InventoryPermissions.ReceivingView]);

        using var none = await world.Admin.ControlAsync(empty);
        using var uncounted = await world.Admin.ControlAsync(half);
        using var forbidden = await viewer.ControlAsync(half);

        Assert.Equal(("lines", ReceiptRules.NoLinesMessage), await StockOperationTestData.FieldErrorAsync(none));
        Assert.Equal(("lines[1].countedDamaged", ReceiptRules.NotCountedMessage(2)), await StockOperationTestData.FieldErrorAsync(uncounted));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Empty(await world.QuantsAsync(bearing.Id));
    }

    [Fact]
    public async Task An_engine_refusal_at_the_control_names_the_receipt_line()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (bearing, passive) = (await world.BearingAsync(), await world.BearingAsync());
        // The first line becomes two posting lines (Gelenler and Hasarlı), so the second line is the third one posted.
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 5, 4, 1), ReceiptTestData.Line(passive.Id, 2, 2, 0));
        using (var made = await world.Admin.PutAsJsonAsync($"/api/products/{passive.Id}", new SaveProductRequest(
            passive.CategoryId, null, passive.BrandId, passive.Designation, passive.Name, passive.UnitId, IsActive: false, RowVersion: passive.RowVersion), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        }

        using var refused = await world.Admin.ControlAsync(receipt);

        Assert.StartsWith("lines[1]", (await StockOperationTestData.FieldErrorAsync(refused)).Field, StringComparison.Ordinal);
        Assert.Empty(await world.QuantsAsync(bearing.Id));
    }

    [Fact]
    public async Task Two_prices_on_one_product_and_lot_refuse_the_control()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world,
            ReceiptTestData.Line(bearing.Id, 5, 5, 0, price: 10m), ReceiptTestData.Line(bearing.Id, 2, 2, 0, conditionId: world.Open, price: 10m));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            // Only a race could leave this behind: the line saves keep one price per product and lot.
            var second = receipt.Lines[1].LineId;
            await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GoodsReceiptLines.Where(l => l.Id == second)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.UnitPrice, 12m), Ct);
        }

        using var refused = await world.Admin.ControlAsync(receipt);

        Assert.Equal(("lines[1].unitPrice", ReceiptRules.OnePriceMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Empty(await world.QuantsAsync(bearing.Id));
    }

    [Fact]
    public async Task Goods_as_on_the_document_go_into_Gelenler_at_its_price_and_the_receipt_closes()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 10, 10, 0, lot: "L1", price: 12.5m));

        var controlled = await world.Admin.ControlledAsync(receipt);

        var quant = Assert.Single(await world.QuantsAsync(bearing.Id));
        var batch = await world.BatchAsync(quant.BatchId);
        var movement = await world.MovementAsync(controlled.ControlMovementId!.Value);
        Assert.Equal((BinKind.Incoming, 10m, DocumentKind.None), (quant.BinKind, quant.Quantity, quant.DocumentKind));
        Assert.Equal((receipt.ArrivalDate, "L1", (Guid?)world.Supplier.Id, DocumentKind.GoodsReceipt, receipt.Id, (decimal?)12.5m),
            (batch.ReceiptDate, batch.LotNo, batch.SupplierId, batch.SourceDocumentKind, batch.SourceDocumentId, batch.UnitCost));
        Assert.Equal((MovementKind.GoodsReceipt, DocumentKind.GoodsReceipt, receipt.Id, (Guid?)world.Supplier.Id),
            (movement.Kind, movement.DocumentKind, movement.DocumentId, movement.PartyId));
        Assert.Equal((ReceiptStatus.Controlled, ReceiptTexts.Closed), (controlled.Status, controlled.StateText));
        Assert.NotNull(controlled.ClosedAt);
        Assert.NotNull(controlled.ControlledAt);
        Assert.Empty(controlled.Discrepancies);
        await world.AssertLedgerMatchesBalancesAsync(bearing.Id);
    }

    [Fact]
    public async Task A_shortage_brings_in_what_was_counted_and_keeps_the_receipt_open()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 10, 8, 0));

        var controlled = await world.Admin.ControlledAsync(receipt);

        Assert.Equal(8m, Assert.Single(await world.QuantsAsync(bearing.Id)).Quantity);
        var shortage = Assert.Single(controlled.Discrepancies);
        Assert.Equal((DiscrepancyType.Short, 2m, DiscrepancyStatus.Open), (shortage.Type, shortage.Quantity, shortage.Status));
        Assert.Equal((ReceiptTexts.HasDiscrepancy, (DateTimeOffset?)null), (controlled.StateText, controlled.ClosedAt));
    }

    [Fact]
    public async Task Damaged_goods_and_the_sound_excess_are_held_in_Hasarli_under_the_receipt_in_the_lines_batch()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 10, 9, 3));

        var controlled = await world.Admin.ControlledAsync(receipt);

        var quants = await world.QuantsAsync(bearing.Id);
        var incoming = Assert.Single(quants, q => q.BinKind == BinKind.Incoming);
        var held = Assert.Single(quants, q => q.BinKind == BinKind.Damaged);
        Assert.Equal((7m, 5m), (incoming.Quantity, held.Quantity));
        Assert.Equal((DocumentKind.GoodsReceipt, receipt.Id), (held.DocumentKind, held.DocumentId));
        Assert.Equal(incoming.BatchId, held.BatchId);
        Assert.Equal([(DiscrepancyType.Excess, 2m), (DiscrepancyType.Damaged, 3m)], controlled.Discrepancies.Select(d => (d.Type, d.Quantity)));
        Assert.All(controlled.Discrepancies, d => Assert.Equal(DiscrepancyStatus.Open, d.Status));
        await world.AssertLedgerMatchesBalancesAsync(bearing.Id);
    }

    [Fact]
    public async Task Hasarli_names_the_receipt_the_goods_wait_under_and_the_line_names_its_batch()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 10, 9, 3));
        Assert.Null(Assert.Single(receipt.Lines).BatchId);

        var controlled = await world.Admin.ControlledAsync(receipt);

        var held = Assert.Single(await world.QuantsAsync(bearing.Id), q => q.BinKind == BinKind.Damaged);
        Assert.Equal(held.BatchId, Assert.Single(controlled.Lines).BatchId);
        var contents = (await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{held.BinId}/contents", Ct))!;
        var row = Assert.Single(contents.Rows);
        Assert.Equal((DocumentKind.GoodsReceipt, receipt.Id, receipt.Code), (row.Document.Kind, row.Document.Id, row.DocumentCode));
    }

    [Fact]
    public async Task Nothing_came_writes_no_movement_and_opens_the_shortage()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 5, 0, 0));

        var controlled = await world.Admin.ControlledAsync(receipt);
        var again = await world.Admin.ControlledAsync(receipt);

        Assert.Equal(0, await ReceiptMovementsAsync(receipt.Id));
        Assert.Null(controlled.ControlMovementId);
        Assert.Equal((ReceiptStatus.Controlled, DiscrepancyType.Short, 5m), (controlled.Status, controlled.Discrepancies.Single().Type, controlled.Discrepancies.Single().Quantity));
        Assert.Single(again.Discrepancies);
    }

    [Fact]
    public async Task The_control_sent_twice_writes_the_stock_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 4, 4, 1));

        var first = await world.Admin.ControlledAsync(receipt);
        var second = await world.Admin.ControlledAsync(receipt);

        Assert.Equal(first.ControlMovementId, second.ControlMovementId);
        Assert.Equal(1, await ReceiptMovementsAsync(receipt.Id));
        Assert.Equal(5m, (await world.QuantsAsync(bearing.Id)).Sum(q => q.Quantity));
        Assert.Equal(2, second.Discrepancies.Count);
    }

    [Fact]
    public async Task Sixteen_controls_at_once_write_one_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 6, 5, 1));

        var answers = await StartLine.RunAsync(16, async _ =>
        {
            using var response = await world.Admin.ControlAsync(receipt);
            return response.StatusCode;
        });

        Assert.All(answers, a => Assert.True(a is HttpStatusCode.OK or HttpStatusCode.Conflict, a.ToString()));
        Assert.Contains(HttpStatusCode.OK, answers);
        Assert.Equal(1, await ReceiptMovementsAsync(receipt.Id));
        Assert.Equal(6m, (await world.QuantsAsync(bearing.Id)).Sum(q => q.Quantity));
        Assert.Single((await world.Admin.ReceiptAsync(receipt.Id)).Discrepancies);
        await world.AssertLedgerMatchesBalancesAsync(bearing.Id);
    }

    [Fact]
    public async Task A_line_changed_since_the_read_is_a_conflict_and_writes_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 4, 4, 0));
        var line = receipt.Lines.Single();
        await world.Admin.SavedLineAsync(receipt.Id, line.LineId, ReceiptTestData.Line(bearing.Id, 4, 3, 1) with { Version = line.Version });

        using var stale = await world.Admin.ControlAsync(receipt);
        using var noVersion = await world.Admin.PostAsJsonAsync($"/api/receipts/{receipt.Id}/control", new FinishControlRequest(null), Ct);

        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (stale.StatusCode, noVersion.StatusCode));
        Assert.Equal(0, await ReceiptMovementsAsync(receipt.Id));
        Assert.Equal(ReceiptStatus.AwaitingControl, (await world.Admin.ReceiptAsync(receipt.Id)).Status);
    }

    [Fact]
    public async Task A_supplier_made_passive_before_the_control_is_refused_plainly()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var supplier = await world.Admin.CreatePartyAsync(isSupplier: true);
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world, supplierId: supplier.Id));
        receipt = await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 1, 1, 0));
        using (var passive = await world.Admin.PutAsJsonAsync($"/api/parties/{supplier.Id}",
            new SavePartyRequest(supplier.Title, PartyKind.Company, IsSupplier: true, IsActive: false), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        using var refused = await world.Admin.ControlAsync(receipt);

        Assert.Equal(("supplierId", ReceiptRules.SupplierPassiveMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Empty(await world.QuantsAsync(bearing.Id));
    }
}

/// <summary>The Giriş Tarihi is the day the goods came, though the control is finished days later (owner ruling S1).</summary>
public sealed class ReceiptControlDayTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    [Fact]
    public async Task The_batch_takes_the_arrival_day_not_the_control_day()
    {
        factory.Clock.Offset = TimeSpan.Zero;
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 3, 3, 0));

        factory.Clock.Offset = TimeSpan.FromDays(2);
        try
        {
            // A new sign-in: the old cookie does not outlive two days.
            using var later = await factory.SignedInAsAdministratorAsync();
            await later.ControlledAsync(receipt);
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
        }

        var batch = await world.BatchAsync(Assert.Single(await world.QuantsAsync(bearing.Id)).BatchId);
        Assert.Equal(receipt.ArrivalDate, batch.ReceiptDate);
    }
}
