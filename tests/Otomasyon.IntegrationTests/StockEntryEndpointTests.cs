using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Stok Giriş (issue 11): Alış girişi (<c>POST /api/stock/entries</c>, a Receipt with its supplier) and Düzeltme girişi
/// (<c>POST /api/stock/entries/adjustments</c>, a reasoned CountAdjustment), and the card's form facts.
/// </summary>
public sealed class StockEntryEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Entries = "/stock/entries";
    private const string Adjustments = "/stock/entries/adjustments";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "AA01", "AA02");

    private static StockOperationRequest Entry(StockWorld world, Guid? supplier, params OperationLine[] lines) =>
        new(StockOperationTestData.NewKey(), lines, SupplierId: supplier);

    [Fact]
    public async Task An_entry_writes_the_balance_and_the_ledger_and_answers_without_a_price()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        using var response = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(product.Id, 10, ToBinId: world.Bin("AA01").Id, UnitPrice: 12.5m, Currency: "USD", Rate: 34.2m)));
        var text = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("12.5", text, StringComparison.Ordinal);
        Assert.DoesNotContain("price", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cost", text, StringComparison.OrdinalIgnoreCase);
        var result = (await response.Content.ReadFromJsonAsync<StockOperationResult>(Ct))!;
        Assert.False(result.AlreadyPosted);
        var line = Assert.Single(result.Lines);
        Assert.Equal((product.Id, 10m, (Guid?)world.Bin("AA01").Id, (Guid?)world.Boxed), (line.ProductId, line.Quantity, line.ToBinId, line.ToConditionId));
        Assert.Equal(10m, await world.QuantityAsync(product.Id, "AA01"));
        var movement = await world.MovementAsync(result.MovementId);
        Assert.Equal((MovementKind.Receipt, (Guid?)null), (movement.Kind, movement.PartyId));
        var batch = await world.BatchAsync(line.BatchId);
        Assert.Equal(((Guid?)world.Supplier.Id, (decimal?)12.5m, "USD"), (batch.SupplierId, batch.UnitCost, batch.CostCurrency));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    /// <summary>The batch keeps the cost of one base unit, which for a unit of a millionth of it is a million times the price.</summary>
    [Fact]
    public async Task A_purchase_price_too_large_per_base_unit_is_refused_at_its_box()
    {
        var world = await WorldAsync();
        var speck = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Zerre"));
        var product = await world.BearingAsync(units: [new ProductUnit(speck.Id, 0.000001m)]);
        OperationLine Line(decimal price) => new(product.Id, 1_000_000, speck.Id, ToBinId: world.Bin("AA01").Id, UnitPrice: price);

        using var refused = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id, new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id), Line(100_000_000)));

        Assert.Equal(("lines[1].unitPrice", MovementRules.CostTooLargeMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Empty(await world.QuantsAsync(product.Id));
        var posted = await world.Admin.OperatedAsync(Entries, Entry(world, world.Supplier.Id, Line(99_000_000)));
        Assert.Equal(99_000_000_000_000m, (await world.BatchAsync(Assert.Single(posted.Lines).BatchId)).UnitCost);
    }

    [Fact]
    public async Task An_entry_without_a_supplier_or_with_a_party_that_is_no_supplier_is_refused()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var line = new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id);

        using var none = await world.Admin.OperateAsync(Entries, Entry(world, null, line));
        using var notSupplier = await world.Admin.OperateAsync(Entries, Entry(world, customer.Id, line));

        Assert.Equal(("supplierId", StockPosting.SupplierRequiredMessage), await StockOperationTestData.FieldErrorAsync(none));
        Assert.Equal("supplierId", (await StockOperationTestData.FieldErrorAsync(notSupplier)).Field);
        Assert.Empty(await world.QuantsAsync(product.Id));
    }

    [Fact]
    public async Task Two_suppliers_make_two_batches_on_the_same_shelf()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var second = await world.Admin.CreatePartyAsync(isSupplier: true);
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3);

        var first = await world.Admin.OperatedAsync(Entries, Entry(world, world.Supplier.Id, new OperationLine(product.Id, 10, ToBinId: world.Bin("AA01").Id)));
        var other = await world.Admin.OperatedAsync(Entries, Entry(world, second.Id,
            new OperationLine(product.Id, 5, ToBinId: world.Bin("AA01").Id, ReceiptDate: day)));

        Assert.NotEqual(first.Lines[0].BatchId, other.Lines[0].BatchId);
        Assert.Equal(2, (await world.QuantsAsync(product.Id)).Count);
        Assert.Equal(((Guid?)second.Id, day), ((await world.BatchAsync(other.Lines[0].BatchId)).SupplierId, (await world.BatchAsync(other.Lines[0].BatchId)).ReceiptDate));
    }

    [Fact]
    public async Task An_untracked_card_gets_Belirtilmemis_and_a_tracked_one_Kutulu_unless_another_is_chosen()
    {
        var world = await WorldAsync();
        var grease = await world.GreaseAsync();
        var bearing = await world.BearingAsync();

        var result = await world.Admin.OperatedAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(grease.Id, 2, ToBinId: world.Bin("AA01").Id),
            new OperationLine(bearing.Id, 2, ToBinId: world.Bin("AA01").Id),
            new OperationLine(bearing.Id, 1, ToBinId: world.Bin("AA02").Id, ToConditionId: world.Open)));

        Assert.Equal([world.Unspecified, world.Boxed, world.Open], result.Lines.Select(l => l.ToConditionId!.Value));
    }

    [Fact]
    public async Task A_lot_is_optional_and_only_for_a_card_that_allows_it()
    {
        var world = await WorldAsync();
        var bearing = await world.BearingAsync();
        var grease = await world.GreaseAsync();

        var withLot = await world.Admin.OperatedAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(bearing.Id, 1, ToBinId: world.Bin("AA01").Id, LotNo: "L-42")));
        await world.Admin.OperatedAsync(Entries, Entry(world, world.Supplier.Id, new OperationLine(bearing.Id, 1, ToBinId: world.Bin("AA01").Id)));
        using var refused = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(grease.Id, 1, ToBinId: world.Bin("AA01").Id, LotNo: "L-42")));

        Assert.Equal("L-42", (await world.BatchAsync(withLot.Lines[0].BatchId)).LotNo);
        Assert.Equal("lines[0].lotNo", (await StockOperationTestData.FieldErrorAsync(refused)).Field);
    }

    [Fact]
    public async Task A_receipt_date_in_the_future_is_refused()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        using var response = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id, ReceiptDate: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3))));

        Assert.Equal("lines[0].receiptDate", (await StockOperationTestData.FieldErrorAsync(response)).Field);
    }

    [Fact]
    public async Task A_fraction_goes_in_only_on_a_fractional_unit()
    {
        var world = await WorldAsync();
        var metres = await world.GreaseAsync(fractional: true);
        var pieces = await world.BearingAsync();

        await world.Admin.OperatedAsync(Entries, Entry(world, world.Supplier.Id, new OperationLine(metres.Id, 2.5m, ToBinId: world.Bin("AA01").Id)));
        using var refused = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(pieces.Id, 2.5m, ToBinId: world.Bin("AA01").Id)));

        Assert.Equal(2.5m, await world.QuantityAsync(metres.Id, "AA01"));
        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(refused)).Field);
    }

    [Fact]
    public async Task An_entry_in_boxes_of_twelve_is_counted_in_pieces()
    {
        var world = await WorldAsync();
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);

        var result = await world.Admin.OperatedAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(product.Id, 2, UnitId: box.Id, ToBinId: world.Bin("AA01").Id)));

        Assert.Equal(24m, Assert.Single(result.Lines).Quantity);
        var line = Assert.Single((await world.MovementAsync(result.MovementId)).Lines);
        Assert.Equal(((Guid?)box.Id, (decimal?)2m), (line.EnteredUnitId, line.EnteredQuantity));
    }

    [Fact]
    public async Task A_passive_card_takes_no_entry()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var request = new SaveProductRequest(
            product.CategoryId, null, product.BrandId, product.Designation, product.Name, product.UnitId, IsActive: false, RowVersion: product.RowVersion);
        using (var update = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        using var response = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id, new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id)));

        Assert.Equal(("lines[0].productId", StockPosting.PassiveCardMessage), await StockOperationTestData.FieldErrorAsync(response));
    }

    [Fact]
    public async Task A_cost_sent_without_the_cost_permission_is_ignored()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        using var clerk = await world.OperatorAsync([InventoryPermissions.StockEntryCreate]);

        var result = await clerk.OperatedAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(product.Id, 3, ToBinId: world.Bin("AA01").Id, UnitPrice: 9.5m, Currency: "XXX", Rate: -1)));

        var batch = await world.BatchAsync(result.Lines[0].BatchId);
        Assert.Equal(((decimal?)null, (string?)null), (batch.UnitCost, batch.CostCurrency));
        Assert.Null(Assert.Single((await world.MovementAsync(result.MovementId)).Lines).UnitPrice);
    }

    [Fact]
    public async Task A_wrong_currency_or_a_rate_with_lira_is_named_for_one_who_may_record_the_cost()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();

        using var currency = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id, UnitPrice: 5, Currency: "GBP")));
        using var rate = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id, UnitPrice: 5, Rate: 2)));

        Assert.Equal("lines[0].currency", (await StockOperationTestData.FieldErrorAsync(currency)).Field);
        Assert.Equal("lines[0].rate", (await StockOperationTestData.FieldErrorAsync(rate)).Field);
    }

    [Fact]
    public async Task A_shelf_of_another_location_is_refused_with_the_transfer_message()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var other = await InventoryTestData.CreateBranchAsync(world.Admin, "S" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        var elsewhere = await InventoryTestData.CreateBinAsync(world.Admin, other.Id, "BB01");

        using var response = await world.Admin.OperateAsync(Entries, Entry(world, world.Supplier.Id,
            new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id),
            new OperationLine(product.Id, 1, ToBinId: elsewhere.Id)));

        Assert.Equal(("lines[1].toBinId", MovementRules.CrossBranchMessage), await StockOperationTestData.FieldErrorAsync(response));
    }

    [Fact]
    public async Task The_same_form_sent_twice_is_written_once()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var request = Entry(world, world.Supplier.Id, new OperationLine(product.Id, 4, ToBinId: world.Bin("AA01").Id));

        var first = await world.Admin.OperatedAsync(Entries, request);
        var again = await world.Admin.OperatedAsync(Entries, request);
        using var changed = await world.Admin.OperateAsync(Entries, request with { Lines = [new OperationLine(product.Id, 5, ToBinId: world.Bin("AA01").Id)] });

        Assert.Equal((first.MovementId, true), (again.MovementId, again.AlreadyPosted));
        Assert.Equal(4m, await world.QuantityAsync(product.Id, "AA01"));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
    }

    [Fact]
    public async Task An_entry_needs_its_permission_and_Islem_at_the_location()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var request = Entry(world, world.Supplier.Id, new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id));
        using var viewer = await world.OperatorAsync([InventoryPermissions.StockView]);
        using var looker = await world.OperatorAsync([InventoryPermissions.StockEntryCreate], BranchAccessLevel.View);

        using var noPermission = await viewer.OperateAsync(Entries, request);
        using var noOperate = await looker.OperateAsync(Entries, request with { IdempotencyKey = StockOperationTestData.NewKey() });

        Assert.Equal(HttpStatusCode.Forbidden, noPermission.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noOperate.StatusCode);
        Assert.Empty(await world.QuantsAsync(product.Id));
    }

    [Fact]
    public async Task An_adjustment_needs_a_reason_and_is_written_as_a_count_surplus_with_the_reason_name()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var found = await world.Admin.ReasonAsync(StockReasonScope.Adjustment, "Rafta bulundu, sistemde yoktu");
        var line = new OperationLine(product.Id, 3, ToBinId: world.Bin("AA02").Id);

        using var noReason = await world.Admin.OperateAsync(Adjustments, new StockOperationRequest(StockOperationTestData.NewKey(), [line]));
        var result = await world.Admin.OperatedAsync(Adjustments, new StockOperationRequest(StockOperationTestData.NewKey(), [line], ReasonId: found.Id, Note: "sayımda"));

        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(noReason)).Field);
        var movement = await world.MovementAsync(result.MovementId);
        Assert.Equal((MovementKind.CountAdjustment, "Rafta bulundu, sistemde yoktu: sayımda", "sayımda"), (movement.Kind, movement.Reason, movement.Note));
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "AA02"));
        Assert.Null((await world.BatchAsync(result.Lines[0].BatchId)).SupplierId);
    }

    [Fact]
    public async Task An_adjustment_refuses_a_supplier_a_price_Gelenler_a_reason_of_another_scope_and_Diger_without_a_note()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var found = await world.Admin.ReasonAsync(StockReasonScope.Adjustment, "Rafta bulundu, sistemde yoktu");
        var other = await world.Admin.ReasonAsync(StockReasonScope.Adjustment, "Diğer");
        var waste = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");
        var line = new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id);
        StockOperationRequest Request(Guid reason, OperationLine row, Guid? supplier = null, string? note = null) =>
            new(StockOperationTestData.NewKey(), [row], SupplierId: supplier, ReasonId: reason, Note: note);

        using var supplier = await world.Admin.OperateAsync(Adjustments, Request(found.Id, line, world.Supplier.Id));
        using var price = await world.Admin.OperateAsync(Adjustments, Request(found.Id, line with { UnitPrice = 3 }));
        using var incoming = await world.Admin.OperateAsync(Adjustments, Request(found.Id, line with { ToBinId = world.Area(BinKind.Incoming).Id }));
        using var scope = await world.Admin.OperateAsync(Adjustments, Request(waste.Id, line));
        using var bare = await world.Admin.OperateAsync(Adjustments, Request(other.Id, line));

        Assert.Equal("supplierId", (await StockOperationTestData.FieldErrorAsync(supplier)).Field);
        Assert.Equal("lines[0].unitPrice", (await StockOperationTestData.FieldErrorAsync(price)).Field);
        Assert.Equal("lines[0].toBinId", (await StockOperationTestData.FieldErrorAsync(incoming)).Field);
        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(scope)).Field);
        Assert.Equal("note", (await StockOperationTestData.FieldErrorAsync(bare)).Field);
        Assert.Empty(await world.QuantsAsync(product.Id));
    }

    [Fact]
    public async Task An_adjustment_needs_the_adjust_permission_not_the_entry_one()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var found = await world.Admin.ReasonAsync(StockReasonScope.Adjustment, "Rafta bulundu, sistemde yoktu");
        using var clerk = await world.OperatorAsync([InventoryPermissions.StockEntryCreate, InventoryPermissions.StockView]);
        using var manager = await world.OperatorAsync([InventoryPermissions.StockEntryAdjust]);
        StockOperationRequest Request() => new(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id)], ReasonId: found.Id);

        using var refused = await clerk.OperateAsync(Adjustments, Request());
        var done = await manager.OperatedAsync(Adjustments, Request());

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(1m, Assert.Single(done.Lines).Quantity);
    }

    [Fact]
    public async Task The_form_facts_of_a_card_name_its_units_and_flags()
    {
        var world = await WorldAsync();
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);

        var form = (await world.Admin.GetFromJsonAsync<ProductStockForm>($"/api/stock/products/{product.Id}/form", Ct))!;
        using var unknown = await world.Admin.GetAsync($"/api/stock/products/{Guid.NewGuid()}/form", Ct);

        Assert.Equal((product.Id, product.InternalCode, true), (form.ProductId, form.InternalCode, form.IsActive));
        Assert.Equal((world.Piece.Id, world.Piece.Name, false), (form.BaseUnitId, form.BaseUnitName, form.BaseUnitAllowsFraction));
        Assert.Equal([new ProductFormUnit(box.Id, box.Name, 12m)], form.Units);
        Assert.True(form.TracksStorageCondition);
        Assert.True(form.AllowsLotNumber);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
