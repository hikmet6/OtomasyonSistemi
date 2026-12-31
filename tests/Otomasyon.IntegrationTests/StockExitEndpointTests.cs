using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Stok Çıkış (issue 11): Sat (<c>/api/stock/sales</c>, with its customer), Fire (<c>/api/stock/waste</c>, reasoned) and
/// İç kullanım (<c>/api/stock/internal-use</c>); the smart pick, a shelf chosen by hand, short stock, and prices.
/// </summary>
public sealed class StockExitEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Sales = "/stock/sales";
    private const string Waste = "/stock/waste";
    private const string InternalUse = "/stock/internal-use";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "AA01", "AA02");

    private static StockOperationRequest Exit(StockWorld world, Guid? customer, params OperationLine[] lines) =>
        new(StockOperationTestData.NewKey(), lines, world.Branch.Id, customer);

    [Fact]
    public async Task A_sale_needs_a_customer_marked_as_one_and_active()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var passive = await world.Admin.PostAsync<PartySummary>(
            "/api/parties", new SavePartyRequest(CatalogTestData.NewName("Cari"), PartyKind.Company, IsCustomer: true, IsActive: false));
        var line = new OperationLine(product.Id, 1);

        using var none = await world.Admin.OperateAsync(Sales, Exit(world, null, line));
        using var supplier = await world.Admin.OperateAsync(Sales, Exit(world, world.Supplier.Id, line));
        using var inactive = await world.Admin.OperateAsync(Sales, Exit(world, passive.Id, line));
        using var unknown = await world.Admin.OperateAsync(Sales, Exit(world, Guid.NewGuid(), line));

        Assert.Equal(("partyId", OperationRules.CustomerRequiredMessage), await StockOperationTestData.FieldErrorAsync(none));
        Assert.Equal(("partyId", StockOperations.NotCustomerMessage), await StockOperationTestData.FieldErrorAsync(supplier));
        Assert.Equal(("partyId", "Pasif bir cari seçilemez."), await StockOperationTestData.FieldErrorAsync(inactive));
        Assert.Equal(("partyId", "Cari bulunamadı."), await StockOperationTestData.FieldErrorAsync(unknown));
        Assert.Equal(5m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task A_sale_is_written_with_its_customer_and_the_smart_pick_takes_open_goods_before_older_boxed_ones()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await world.ReceiveAsync(product.Id, "AA01", 5, today.AddDays(-10), world.Boxed);
        await world.ReceiveAsync(product.Id, "AA02", 3, today.AddDays(-1), world.Open);

        var result = await world.Admin.OperatedAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 2, UnitPrice: 125)));

        var line = Assert.Single(result.Lines);
        Assert.Equal(((Guid?)world.Bin("AA02").Id, (Guid?)world.Open, 2m), (line.FromBinId, line.FromConditionId, line.Quantity));
        var movement = await world.MovementAsync(result.MovementId);
        Assert.Equal((MovementKind.Sale, (Guid?)customer.Id), (movement.Kind, movement.PartyId));
        Assert.Equal(((decimal?)125m, "TRY"), (movement.Lines.Single().UnitPrice, movement.Lines.Single().PriceCurrency));
        Assert.Equal(1m, await world.QuantityAsync(product.Id, "AA02"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_shelf_chosen_by_hand_is_where_the_goods_come_from()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5, condition: world.Boxed);
        await world.ReceiveAsync(product.Id, "AA02", 3, condition: world.Open);

        var result = await world.Admin.OperatedAsync(Sales, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2, FromBinId: world.Bin("AA01").Id)], PartyId: customer.Id));

        Assert.Equal((Guid?)world.Bin("AA01").Id, Assert.Single(result.Lines).FromBinId);
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task More_than_there_is_answers_409_with_what_there_is_and_changes_nothing()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var before = await world.MovementCountAsync();

        using var response = await world.Admin.OperateAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 999)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await StockOperationTestData.ProblemAsync(response);
        Assert.Equal(5m, problem.GetProperty("available").GetDecimal());
        Assert.Equal("lines[0].quantity", problem.GetProperty("field").GetString());
        Assert.Equal("Bu lokasyonda 5 var, 999 istendi.", problem.GetProperty("detail").GetString());
        Assert.Equal(5m, await world.QuantityAsync(product.Id, "AA01"));
        Assert.Equal(before, await world.MovementCountAsync());
    }

    [Fact]
    public async Task Waste_needs_a_reason_and_may_come_out_of_Hasarli()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));
        var broken = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kırık / hasarlı");

        using var noReason = await world.Admin.OperateAsync(Waste, Exit(world, null, new OperationLine(product.Id, 1)));
        var result = await world.Admin.OperatedAsync(Waste, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2, FromBinId: world.Area(BinKind.Damaged).Id)], ReasonId: broken.Id));

        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(noReason)).Field);
        Assert.Equal((Guid?)world.Area(BinKind.Damaged).Id, Assert.Single(result.Lines).FromBinId);
        Assert.Equal("Kırık / hasarlı", (await world.MovementAsync(result.MovementId)).Reason);
        Assert.Equal(0m, await world.QuantityAsync(product.Id, BinAreas.DamagedCode));
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task Waste_takes_no_price_and_no_customer()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var broken = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");

        using var price = await world.Admin.OperateAsync(Waste, Exit(world, null, new OperationLine(product.Id, 1, UnitPrice: 3)) with { ReasonId = broken.Id });
        using var party = await world.Admin.OperateAsync(Waste, Exit(world, customer.Id, new OperationLine(product.Id, 1)) with { ReasonId = broken.Id });

        Assert.Equal("lines[0].unitPrice", (await StockOperationTestData.FieldErrorAsync(price)).Field);
        Assert.Equal("partyId", (await StockOperationTestData.FieldErrorAsync(party)).Field);
    }

    [Fact]
    public async Task Internal_use_goes_out_with_its_note_and_an_optional_price()
    {
        var world = await WorldAsync();
        var product = await world.GreaseAsync(fractional: true);
        await world.ReceiveAsync(product.Id, "AA01", 10);

        var result = await world.Admin.OperatedAsync(InternalUse, Exit(world, null, new OperationLine(product.Id, 1.5m, UnitPrice: 40)) with { Note = "Atölye" });

        var movement = await world.MovementAsync(result.MovementId);
        Assert.Equal((MovementKind.InternalUse, "Atölye", (Guid?)null), (movement.Kind, movement.Note, movement.PartyId));
        Assert.Equal((decimal?)40m, movement.Lines.Single().UnitPrice);
        Assert.Equal(8.5m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task A_sale_price_sent_without_the_price_permission_is_ignored()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        using var seller = await world.OperatorAsync([InventoryPermissions.StockExitSell]);

        var result = await seller.OperatedAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 99, Currency: "GBP")));

        var line = (await world.MovementAsync(result.MovementId)).Lines.Single();
        Assert.Equal(((decimal?)null, (string?)null), (line.UnitPrice, line.PriceCurrency));
    }

    [Fact]
    public async Task A_currency_and_rate_are_checked_for_one_who_may_record_the_price()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);

        using var currency = await world.Admin.OperateAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 5, Currency: "GBP")));
        using var rate = await world.Admin.OperateAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 5, Currency: "TRY", Rate: 1)));
        var euro = await world.Admin.OperatedAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 5, Currency: "eur", Rate: 36.5m)));

        Assert.Equal("lines[0].currency", (await StockOperationTestData.FieldErrorAsync(currency)).Field);
        Assert.Equal("lines[0].rate", (await StockOperationTestData.FieldErrorAsync(rate)).Field);
        var line = (await world.MovementAsync(euro.MovementId)).Lines.Single();
        Assert.Equal(("EUR", (decimal?)36.5m), (line.PriceCurrency, line.PriceRate));
    }

    [Fact]
    public async Task A_passive_card_still_goes_out()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var request = new SaveProductRequest(
            product.CategoryId, null, product.BrandId, product.Designation, product.Name, product.UnitId, IsActive: false, RowVersion: product.RowVersion);
        using (var update = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        await world.Admin.OperatedAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 2)));

        Assert.Equal(3m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task A_shelf_of_another_location_is_refused_and_an_exit_without_a_location_names_it()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        await other.ReceiveAsync(product.Id, "BB01", 5);

        using var elsewhere = await world.Admin.OperateAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 1, FromBinId: other.Bin("BB01").Id)));
        using var nowhere = await world.Admin.OperateAsync(Sales, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], PartyId: customer.Id));

        Assert.Equal(("lines[0].fromBinId", MovementRules.CrossBranchMessage), await StockOperationTestData.FieldErrorAsync(elsewhere));
        Assert.Equal(("branchId", OperationRules.LocationRequiredMessage), await StockOperationTestData.FieldErrorAsync(nowhere));
        Assert.Equal(5m, await other.QuantityAsync(product.Id, "BB01"));
    }

    [Fact]
    public async Task Each_exit_needs_its_own_permission()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var lost = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");
        using var warehouse = await world.OperatorAsync([InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitInternalUse]);

        using var sale = await warehouse.OperateAsync(Sales, Exit(world, customer.Id, new OperationLine(product.Id, 1)));
        var waste = await warehouse.OperatedAsync(Waste, Exit(world, null, new OperationLine(product.Id, 1)) with { ReasonId = lost.Id });
        var use = await warehouse.OperatedAsync(InternalUse, Exit(world, null, new OperationLine(product.Id, 1)));

        Assert.Equal(HttpStatusCode.Forbidden, sale.StatusCode);
        Assert.NotEqual(waste.MovementId, use.MovementId);
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "AA01"));
    }
}
