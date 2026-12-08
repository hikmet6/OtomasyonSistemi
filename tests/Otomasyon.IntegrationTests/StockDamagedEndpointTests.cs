using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Hasarlı / Bozuk (issue 11): Hasarlıya al (<c>/api/stock/damaged</c>) and Rafa geri al (<c>/api/stock/damaged/restore</c>).</summary>
public sealed class StockDamagedEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Damaged = "/stock/damaged";
    private const string Restore = "/stock/damaged/restore";

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "AA01", "AA02");

    [Fact]
    public async Task Goods_marked_damaged_go_to_the_locations_Hasarli_with_an_optional_reason()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var transport = await world.Admin.ReasonAsync(StockReasonScope.Damage, "Taşımada hasar");

        var plain = await world.Admin.OperatedAsync(Damaged, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], world.Branch.Id));
        var reasoned = await world.Admin.OperatedAsync(Damaged, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, FromBinId: world.Bin("AA01").Id)], ReasonId: transport.Id));
        using var target = await world.Admin.OperateAsync(Damaged, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, ToBinId: world.Bin("AA02").Id)], world.Branch.Id));

        Assert.Equal((Guid?)world.Area(BinKind.Damaged).Id, Assert.Single(plain.Lines).ToBinId);
        Assert.Null((await world.MovementAsync(plain.MovementId)).Reason);
        Assert.Equal("Taşımada hasar", (await world.MovementAsync(reasoned.MovementId)).Reason);
        Assert.Equal("lines[0].toBinId", (await StockOperationTestData.FieldErrorAsync(target)).Field);
        Assert.Equal((2m, 3m), (await world.QuantityAsync(product.Id, BinAreas.DamagedCode), await world.QuantityAsync(product.Id, "AA01")));
    }

    [Fact]
    public async Task Goods_restored_from_Hasarli_go_to_the_shelf_named_in_the_condition_asked_for()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5, condition: world.Boxed);
        await world.Admin.OperatedAsync(Damaged, new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2)], world.Branch.Id));

        using var noTarget = await world.Admin.OperateAsync(Restore, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], world.Branch.Id));
        var result = await world.Admin.OperatedAsync(Restore, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, ToBinId: world.Bin("AA02").Id, ToConditionId: world.Open)], world.Branch.Id));

        Assert.Equal("lines[0].toBinId", (await StockOperationTestData.FieldErrorAsync(noTarget)).Field);
        var line = Assert.Single(result.Lines);
        Assert.Equal(((Guid?)world.Area(BinKind.Damaged).Id, (Guid?)world.Bin("AA02").Id, (Guid?)world.Open), (line.FromBinId, line.ToBinId, line.ToConditionId));
        Assert.Equal(MovementKind.RestoreFromDamaged, (await world.MovementAsync(result.MovementId)).Kind);
        Assert.Equal(1m, await world.QuantityAsync(product.Id, BinAreas.DamagedCode));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task Waste_is_written_from_Hasarli_when_the_area_is_named_and_the_shelves_stay_untouched()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5, condition: world.Boxed);
        await world.Admin.OperatedAsync(Damaged, new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2)], world.Branch.Id));
        var lost = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");
        var area = world.Area(BinKind.Damaged).Id;

        var result = await world.Admin.OperatedAsync("/stock/waste", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2, FromBinId: area, FromConditionId: world.Boxed)], world.Branch.Id, ReasonId: lost.Id));

        Assert.Equal((Guid?)area, Assert.Single(result.Lines).FromBinId);
        Assert.Equal((MovementKind.Waste, "Kayıp"), ((await world.MovementAsync(result.MovementId)).Kind, (await world.MovementAsync(result.MovementId)).Reason));
        Assert.Equal((0m, 3m), (await world.QuantityAsync(product.Id, BinAreas.DamagedCode), await world.QuantityAsync(product.Id, "AA01")));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task Marking_damaged_does_not_allow_restoring()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        using var warehouse = await world.OperatorAsync([InventoryPermissions.DamagedMark]);

        await warehouse.OperatedAsync(Damaged, new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], world.Branch.Id));
        using var restore = await warehouse.OperateAsync(Restore, new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, ToBinId: world.Bin("AA01").Id)], world.Branch.Id));

        Assert.Equal(HttpStatusCode.Forbidden, restore.StatusCode);
        Assert.Equal(1m, await world.QuantityAsync(product.Id, BinAreas.DamagedCode));
    }
}
