using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Receiving;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Goods receipt documents (T2-01, K1–K4, K14): opened once per form with an <c>MK-</c> code, lines entered and counted in
/// base units, one line per product, lot and condition, one price per product and lot, no stock before the control, the
/// permissions and the location, the price kept from those without the cost permission.
/// </summary>
public sealed class ReceiptDocumentTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_receipt_opens_with_its_code_and_the_same_form_opens_it_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var request = ReceiptTestData.Open(world, externalNo: " İRS-1 ");

        using var first = await world.Admin.OpenReceiptAsync(request);
        using var again = await world.Admin.OpenReceiptAsync(request);
        var opened = await ReceiptTestData.ReadAsync(first);
        var replayed = await ReceiptTestData.ReadAsync(again);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.StatusCode, again.StatusCode));
        Assert.Equal(opened.Id, replayed.Id);
        Assert.Matches("^MK-[0-9]{6}$", opened.Code);
        Assert.Equal((ReceiptStatus.AwaitingControl, ReceiptTexts.AwaitingControl, "İRS-1"), (opened.Status, opened.StateText, opened.ExternalNo));
        Assert.Equal((world.Supplier.Id, world.Branch.Id), (opened.SupplierId, opened.BranchId));
        Assert.True(opened.CanPerform);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GoodsReceipts.CountAsync(r => r.Id == opened.Id, Ct));
    }

    [Fact]
    public async Task A_receipt_needs_an_active_supplier_and_an_arrival_day_not_ahead()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var passive = await world.Admin.PostAsync<PartySummary>("/api/parties",
            new SavePartyRequest(CatalogTestData.NewName("Cari"), PartyKind.Company, IsSupplier: true, IsActive: false));

        using var none = await world.Admin.OpenReceiptAsync(ReceiptTestData.Open(world) with { SupplierId = null });
        using var notSupplier = await world.Admin.OpenReceiptAsync(ReceiptTestData.Open(world, supplierId: customer.Id));
        using var inactive = await world.Admin.OpenReceiptAsync(ReceiptTestData.Open(world, supplierId: passive.Id));
        using var ahead = await world.Admin.OpenReceiptAsync(ReceiptTestData.Open(world, arrival: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3)));
        using var longNo = await world.Admin.OpenReceiptAsync(ReceiptTestData.Open(world, externalNo: new string('X', ReceiptLimits.ExternalNoLength + 1)));
        using var noKey = await world.Admin.OpenReceiptAsync(ReceiptTestData.Open(world) with { IdempotencyKey = " " });

        Assert.Equal(("supplierId", ReceiptRules.SupplierRequiredMessage), await StockOperationTestData.FieldErrorAsync(none));
        Assert.Equal(("supplierId", PartyRules.SupplierMessage), await StockOperationTestData.FieldErrorAsync(notSupplier));
        Assert.Equal(("supplierId", PartyRules.SupplierMessage), await StockOperationTestData.FieldErrorAsync(inactive));
        Assert.Equal("arrivalDate", (await StockOperationTestData.FieldErrorAsync(ahead)).Field);
        Assert.Equal("externalNo", (await StockOperationTestData.FieldErrorAsync(longNo)).Field);
        Assert.Equal("idempotencyKey", (await StockOperationTestData.FieldErrorAsync(noKey)).Field);
    }

    [Fact]
    public async Task A_line_is_written_once_per_client_id_and_once_per_product_lot_and_condition()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var lineId = Guid.NewGuid();
        var line = ReceiptTestData.Line(bearing.Id, 10, lot: "l-7");

        await world.Admin.SavedLineAsync(receipt.Id, lineId, line);
        var replayed = await world.Admin.SavedLineAsync(receipt.Id, lineId, line);
        using var twin = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), line);
        await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), line with { LotNo = "L-8" });
        var detail = await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), line with { ConditionId = world.Open });

        var stored = Assert.Single(replayed.Lines);
        Assert.Equal((lineId, 1, "L-7", world.Boxed, 10m, (decimal?)null), (stored.LineId, stored.LineNo, stored.LotNo, stored.ConditionId, stored.DocumentQuantity, stored.CountedSound));
        Assert.Equal(("productId", ReceiptRules.DuplicateLineMessage(1)), await StockOperationTestData.FieldErrorAsync(twin));
        Assert.Equal([1, 2, 3], detail.Lines.Select(l => l.LineNo));
    }

    [Fact]
    public async Task The_lines_of_one_product_and_lot_keep_one_price()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 5, price: 10m));

        using var other = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 2, conditionId: world.Open, price: 12m));
        using var wrongCurrency = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 2, conditionId: world.Open, price: 10m) with { Currency = "USD" });
        var same = await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 2, conditionId: world.Open, price: 10m));
        var otherLot = await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 2, lot: "B", price: 12m));
        using var badPrice = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 2, lot: "C", price: -1m));

        Assert.Equal(("unitPrice", "Aynı ürün ve lotun satırlarında fiyat aynı olmalı. Değiştirmek için önce fiyatı boşaltıp kaydedin, sonra yenisini yazın."), await StockOperationTestData.FieldErrorAsync(other));
        Assert.Equal(("unitPrice", "Aynı ürün ve lotun satırlarında fiyat aynı olmalı. Değiştirmek için önce fiyatı boşaltıp kaydedin, sonra yenisini yazın."), await StockOperationTestData.FieldErrorAsync(wrongCurrency));
        Assert.Equal(2, same.Lines.Count);
        Assert.Equal([10m, 10m, 12m], otherLot.Lines.Select(l => l.UnitPrice!.Value));
        Assert.Equal("unitPrice", (await StockOperationTestData.FieldErrorAsync(badPrice)).Field);
    }

    [Fact]
    public async Task Quantities_are_in_the_base_unit_and_a_passive_or_serial_card_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var serial = await world.BearingAsync(tracking: TrackingType.Serial);
        var passive = await world.BearingAsync();
        using (var made = await world.Admin.PutAsJsonAsync($"/api/products/{passive.Id}", new SaveProductRequest(
            passive.CategoryId, null, passive.BrandId, passive.Designation, passive.Name, passive.UnitId, IsActive: false, RowVersion: passive.RowVersion), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        }

        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));

        using var half = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 1.5m));
        using var negative = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, -1m));
        using var halfCounted = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 1, sound: 0.5m));
        using var serialLine = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(serial.Id, 1));
        using var passiveLine = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(passive.Id, 1));
        using var unknown = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(Guid.NewGuid(), 1));
        var notOnPaper = await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 0, sound: 2, damaged: 0));

        Assert.Equal(("documentQuantity", StockQuantityRules.WholeMessage), await StockOperationTestData.FieldErrorAsync(half));
        Assert.Equal("documentQuantity", (await StockOperationTestData.FieldErrorAsync(negative)).Field);
        Assert.Equal(("countedSound", StockQuantityRules.WholeMessage), await StockOperationTestData.FieldErrorAsync(halfCounted));
        Assert.Equal(("productId", StockPosting.SerialMessage), await StockOperationTestData.FieldErrorAsync(serialLine));
        Assert.Equal(("productId", StockPosting.PassiveCardMessage), await StockOperationTestData.FieldErrorAsync(passiveLine));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal((0m, 2m, 0m), (notOnPaper.Lines[0].DocumentQuantity, notOnPaper.Lines[0].CountedSound, notOnPaper.Lines[0].CountedDamaged));
    }

    [Fact]
    public async Task Nothing_changes_the_stock_before_the_control_and_an_open_line_keeps_the_card_in_use()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var movements = await world.MovementCountAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var usage = scope.ServiceProvider.GetRequiredService<IStockUsage>();
        Assert.False(await usage.HasStockOrMovementsAsync(bearing.Id, Ct));

        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var lineId = Guid.NewGuid();
        var counted = await world.Admin.SavedLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 10, 8, 2));

        Assert.Empty(await world.QuantsAsync(bearing.Id));
        Assert.Equal(movements, await world.MovementCountAsync());
        Assert.True(await usage.HasStockOrMovementsAsync(bearing.Id, Ct));

        using var removed = await world.Admin.DeleteAsync($"/api/receipts/{receipt.Id}/lines/{lineId}", Ct);
        using var again = await world.Admin.DeleteAsync($"/api/receipts/{receipt.Id}/lines/{lineId}", Ct);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (removed.StatusCode, again.StatusCode));
        Assert.Empty((await world.Admin.ReceiptAsync(receipt.Id)).Lines);
        Assert.False(await usage.HasStockOrMovementsAsync(bearing.Id, Ct));
        Assert.Single(counted.Lines);
    }

    [Fact]
    public async Task A_line_changed_on_another_device_is_a_conflict()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var lineId = Guid.NewGuid();
        var read = (await world.Admin.SavedLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 10))).Lines.Single().Version;

        var phone = await world.Admin.SavedLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 10, sound: 9) with { Version = read });
        using var tablet = await world.Admin.SaveLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 10, sound: 7) with { Version = read });
        using var blind = await world.Admin.SaveLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 10, sound: 6));
        using var otherProduct = await world.Admin.SaveLineAsync(receipt.Id, lineId,
            ReceiptTestData.Line((await world.BearingAsync()).Id, 10, sound: 9) with { Version = phone.Lines.Single().Version });

        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (tablet.StatusCode, blind.StatusCode));
        Assert.Equal("productId", (await StockOperationTestData.FieldErrorAsync(otherProduct)).Field);
        Assert.Equal(9m, (await world.Admin.ReceiptAsync(receipt.Id)).Lines.Single().CountedSound);
        Assert.NotEqual(receipt.Version, phone.Version);
    }

    [Fact]
    public async Task The_permissions_and_the_location_guard_every_call()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var viewer = await world.OperatorAsync([InventoryPermissions.ReceivingView]);
        var looker = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform], BranchAccessLevel.View);
        var elsewhere = await StockWorld.CreateAsync(factory, true, "BB01");
        var stranger = await elsewhere.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform]);
        var nobody = await world.OperatorAsync([InventoryPermissions.StockView]);

        using var viewerOpens = await viewer.OpenReceiptAsync(ReceiptTestData.Open(world));
        using var lookerOpens = await looker.OpenReceiptAsync(ReceiptTestData.Open(world));
        using var lookerLine = await looker.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 1));
        using var strangerReads = await stranger.GetAsync($"/api/receipts/{receipt.Id}", Ct);
        using var nobodyReads = await nobody.GetAsync("/api/receipts", Ct);
        using var unknown = await world.Admin.GetAsync($"/api/receipts/{Guid.NewGuid()}", Ct);
        var seen = await viewer.ReceiptAsync(receipt.Id);
        var strangersList = await stranger.GetFromJsonAsync<ReceiptList>("/api/receipts?state=all", Ct);
        var viewersList = await viewer.GetFromJsonAsync<ReceiptList>($"/api/receipts?branchId={world.Branch.Id}&state=all", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, viewerOpens.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, lookerOpens.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, lookerLine.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, strangerReads.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nobodyReads.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.False(seen.CanPerform);
        Assert.DoesNotContain(strangersList!.Items, r => r.Id == receipt.Id);
        Assert.Contains(viewersList!.Items, r => r.Id == receipt.Id && r.Code == receipt.Code && r.StateText == ReceiptTexts.AwaitingControl);
    }

    [Fact]
    public async Task A_lot_change_without_the_cost_permission_keeps_one_price_per_product_and_lot()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var clerk = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform]);
        var (first, second, third) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await world.Admin.SavedLineAsync(receipt.Id, first, ReceiptTestData.Line(bearing.Id, 5, lot: "A", price: 10m));
        await world.Admin.SavedLineAsync(receipt.Id, second, ReceiptTestData.Line(bearing.Id, 2, conditionId: world.Open, lot: "B", price: 12m));
        var read = await world.Admin.SavedLineAsync(receipt.Id, third, ReceiptTestData.Line(bearing.Id, 1, conditionId: world.Open, lot: "C"));

        using var moved = await clerk.SaveLineAsync(receipt.Id, second,
            ReceiptTestData.Line(bearing.Id, 2, conditionId: world.Open, lot: "A") with { Version = read.Lines[1].Version });
        var unpriced = await clerk.SavedLineAsync(receipt.Id, third,
            ReceiptTestData.Line(bearing.Id, 1, conditionId: world.Open, lot: "A") with { Version = read.Lines[2].Version });
        var admin = await world.Admin.ReceiptAsync(receipt.Id);

        Assert.Equal(("lotNo", ReceiptRules.OnePriceMessage), await StockOperationTestData.FieldErrorAsync(moved));
        Assert.Equal("B", unpriced.Lines[1].LotNo);
        Assert.Equal([("A", 10m), ("B", 12m), ("A", 10m)], admin.Lines.Select(l => (l.LotNo!, l.UnitPrice!.Value)));
    }

    /// <summary>An emptied price is empty on every line of its product and lot (K3: one price); the other lots keep theirs.</summary>
    [Fact]
    public async Task A_price_emptied_on_purpose_is_emptied_for_its_product_and_lot()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var clerk = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform]);
        var first = Guid.NewGuid();
        var line = ReceiptTestData.Line(bearing.Id, 5, lot: "A");
        await world.Admin.SavedLineAsync(receipt.Id, first, line with { UnitPrice = 10m, Currency = "USD", Rate = 35m });
        await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), line with { ConditionId = world.Open });
        var read = await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), line with { LotNo = "B", UnitPrice = 12m });
        Assert.Equal([10m, 10m, 12m], read.Lines.Select(l => l.UnitPrice));

        // Without the permission nothing is emptied, and an empty price that nobody emptied leaves the stored one.
        var clerks = await clerk.SavedLineAsync(receipt.Id, first, line with { CountedSound = 4, Version = read.Lines[0].Version, ClearPrice = true });
        var kept = await world.Admin.SavedLineAsync(receipt.Id, first, line with { CountedSound = 5, Version = clerks.Lines[0].Version });
        Assert.Equal([10m, 10m, 12m], kept.Lines.Select(l => l.UnitPrice));

        var emptying = line with { CountedSound = 5, Version = kept.Lines[0].Version, ClearPrice = true };
        var emptied = await world.Admin.SavedLineAsync(receipt.Id, first, emptying);
        var again = await world.Admin.SavedLineAsync(receipt.Id, first, emptying);
        Assert.Equal([(null, null, null), (null, null, null), (12m, "TRY", null)], emptied.Lines.Select(l => (l.UnitPrice, l.Currency, l.Rate)));
        Assert.Equal(emptied.Version, again.Version);

        // The way to another price for a lot of two lines; and into a priced lot the line takes that lot's price.
        var repriced = await world.Admin.SavedLineAsync(receipt.Id, first, line with { CountedSound = 5, UnitPrice = 11m, Version = emptied.Lines[0].Version });
        Assert.Equal([11m, 11m, 12m], repriced.Lines.Select(l => l.UnitPrice));
        var moved = await world.Admin.SavedLineAsync(receipt.Id, repriced.Lines[1].LineId,
            line with { ConditionId = world.Open, LotNo = "B", Version = repriced.Lines[1].Version, ClearPrice = true });
        Assert.Equal([11m, 12m, 12m], moved.Lines.Select(l => l.UnitPrice));
    }

    [Fact]
    public async Task A_price_needs_the_cost_permission_and_stays_when_someone_without_it_changes_the_line()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var clerk = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform]);
        var lineId = Guid.NewGuid();
        var priced = await world.Admin.SavedLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 10, price: 10m) with { Currency = "usd", Rate = 35m });

        using var counted = await clerk.SaveLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 10, sound: 10, price: 1m) with { Version = priced.Lines[0].Version });
        var text = await counted.Content.ReadAsStringAsync(Ct);
        var twin = await clerk.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 1, conditionId: world.Open));
        var admin = await world.Admin.ReceiptAsync(receipt.Id);

        Assert.Equal(HttpStatusCode.OK, counted.StatusCode);
        using (var json = JsonDocument.Parse(text))
        {
            var line = json.RootElement.GetProperty("lines")[0];
            Assert.False(line.TryGetProperty("unitPrice", out _));
            Assert.False(line.TryGetProperty("currency", out _));
            Assert.False(json.RootElement.GetProperty("showsPrice").GetBoolean());
        }

        Assert.All(twin.Lines, l => Assert.Null(l.UnitPrice));
        Assert.Equal([(10m, "USD", 35m), (10m, "USD", 35m)], admin.Lines.Select(l => (l.UnitPrice!.Value, l.Currency!, l.Rate!.Value)));
        Assert.Equal(10m, admin.Lines[0].CountedSound);
        Assert.True(admin.ShowsPrice);
    }

    [Fact]
    public async Task A_receipt_waiting_for_its_control_changes_its_header_and_is_cancelled_with_a_reason()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var supplier = await world.Admin.CreatePartyAsync(isSupplier: true);
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);

        using var changed = await world.Admin.PutAsJsonAsync($"/api/receipts/{receipt.Id}", new ChangeReceiptRequest(receipt.Version, supplier.Id, yesterday, "F-9", "not"), Ct);
        var header = await ReceiptTestData.ReadAsync(changed);
        using var noReason = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(null));
        using var cancelled = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id, "çift açıldı"));
        var after = await ReceiptTestData.ReadAsync(cancelled);
        using var lateLine = await world.Admin.SaveLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(bearing.Id, 1));
        using var lateHeader = await world.Admin.PutAsJsonAsync($"/api/receipts/{receipt.Id}", new ChangeReceiptRequest(after.Version, supplier.Id, yesterday, "F-10", null), Ct);
        using var again = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));

        Assert.Equal((supplier.Id, yesterday, "F-9", "not"), (header.SupplierId, header.ArrivalDate, header.ExternalNo, header.Note));
        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(noReason)).Field);
        Assert.Equal((ReceiptStatus.Cancelled, ReceiptTexts.Cancelled, "Yanlış girildi: çift açıldı"), (after.Status, after.StateText, after.CancelReason));
        Assert.NotNull(after.CancelledAt);
        Assert.Equal(HttpStatusCode.Conflict, lateLine.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, lateHeader.StatusCode);
        Assert.Contains(ReceiptRules.HeaderNotAwaitingMessage, await ProblemDetailAsync(lateHeader), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task The_same_line_sent_again_leaves_the_receipt_version_so_a_control_read_before_still_goes_through()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var lineId = Guid.NewGuid();
        var line = ReceiptTestData.Line(bearing.Id, 3, 3, 0);
        var read = await world.Admin.SavedLineAsync(receipt.Id, lineId, line);

        var again = await world.Admin.SavedLineAsync(receipt.Id, lineId, line with { Version = read.Lines[0].Version });
        var controlled = await world.Admin.ControlledAsync(read);

        Assert.Equal(read.Version, again.Version);
        Assert.Equal(ReceiptStatus.Controlled, controlled.Status);
    }

    [Fact]
    public async Task A_header_form_opened_before_another_change_is_refused_and_the_other_change_stays()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var read = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var yesterday = read.ArrivalDate.AddDays(-1);
        var url = $"/api/receipts/{read.Id}";
        using var first = await world.Admin.PutAsJsonAsync(url, new ChangeReceiptRequest(read.Version, read.SupplierId, yesterday), Ct);

        using var stale = await world.Admin.PutAsJsonAsync(url, new ChangeReceiptRequest(read.Version, read.SupplierId, read.ArrivalDate, null, "not"), Ct);
        using var unversioned = await world.Admin.PutAsJsonAsync(url, new ChangeReceiptRequest(null, read.SupplierId, read.ArrivalDate, null, "not"), Ct);
        var now = await world.Admin.ReceiptAsync(read.Id);
        using var again = await world.Admin.PutAsJsonAsync(url, new ChangeReceiptRequest(now.Version, read.SupplierId, now.ArrivalDate, null, "not"), Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (stale.StatusCode, unversioned.StatusCode));
        Assert.Contains(ReceiptRules.HeaderStaleMessage, await ProblemDetailAsync(stale), StringComparison.Ordinal);
        Assert.Equal((yesterday, (string?)null), (now.ArrivalDate, now.Note));
        Assert.Equal((yesterday, "not"), await HeaderAsync(again));

        static async Task<(DateOnly, string?)> HeaderAsync(HttpResponseMessage response)
        {
            var header = await ReceiptTestData.ReadAsync(response);
            return (header.ArrivalDate, header.Note);
        }
    }

    private static async Task<string> ProblemDetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(Ct)).GetProperty("detail").GetString()!;

    [Fact]
    public async Task A_saved_line_keeps_its_product()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (bearing, other) = (await world.BearingAsync(), await world.BearingAsync());
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var lineId = Guid.NewGuid();
        var read = await world.Admin.SavedLineAsync(receipt.Id, lineId, ReceiptTestData.Line(bearing.Id, 3));

        using var refused = await world.Admin.SaveLineAsync(receipt.Id, lineId, ReceiptTestData.Line(other.Id, 3) with { Version = read.Lines[0].Version });

        Assert.Equal(("productId", ReceiptRules.LineProductMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Equal(bearing.Id, Assert.Single((await world.Admin.ReceiptAsync(receipt.Id)).Lines).ProductId);
    }

    [Fact]
    public async Task Seeing_a_receipt_is_not_enough_to_cancel_it_before_its_control()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var viewer = await world.OperatorAsync([InventoryPermissions.ReceivingView]);

        using var refused = await viewer.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(ReceiptStatus.AwaitingControl, (await world.Admin.ReceiptAsync(receipt.Id)).Status);
    }
}
