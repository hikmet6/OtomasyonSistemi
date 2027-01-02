using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A stock form saved just after another location was chosen is for the new location and may still name a shelf of the one before
/// (<see cref="ChosenLocationTests"/>). The server writes no such request, whichever form it comes from. The goods are at both locations, and the same
/// request for the shelf's own location is written: the location is all that is wrong with it.
/// </summary>
public sealed class OtherLocationShelfTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(StockOperationKind.Entry, "toBinId")]
    [InlineData(StockOperationKind.Adjustment, "toBinId")]
    [InlineData(StockOperationKind.Sale, "fromBinId")]
    [InlineData(StockOperationKind.Waste, "fromBinId")]
    [InlineData(StockOperationKind.Waste, "fromBinId", true)]
    [InlineData(StockOperationKind.InternalUse, "fromBinId")]
    [InlineData(StockOperationKind.Move, "fromBinId")]
    [InlineData(StockOperationKind.Correction, "fromBinId")]
    [InlineData(StockOperationKind.ConditionChange, "fromBinId")]
    [InlineData(StockOperationKind.Damage, "fromBinId")]
    [InlineData(StockOperationKind.Restore, "toBinId")]
    public async Task A_stock_form_that_names_a_shelf_of_the_location_before_is_not_written(StockOperationKind kind, string field, bool fromHasarli = false)
    {
        var (before, now, line) = await StartAsync();
        line.FromBin = fromHasarli ? before.Area(BinKind.Damaged) : before.Bin("AA01");
        line.ToBin = before.Bin(kind is StockOperationKind.Move or StockOperationKind.Correction ? "AA02" : "AA01");
        var form = new StockOperationRequest(
            StockOperationTestData.NewKey(), [line.ToLine(kind, mayPrice: false)], now.Branch.Id,
            PartyId: kind == StockOperationKind.Sale ? (await before.Admin.CreatePartyAsync(isSupplier: false)).Id : null,
            SupplierId: kind == StockOperationKind.Entry ? before.Supplier.Id : null,
            ReasonId: await ReasonAsync(before, kind));
        var written = await before.MovementCountAsync();

        using var refused = await SendAsync(form);
        Assert.Equal(($"lines[0].{field}", MovementRules.CrossBranchMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Equal(written, await before.MovementCountAsync());

        using var taken = await SendAsync(form with { BranchId = before.Branch.Id });
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);

        Task<HttpResponseMessage> SendAsync(StockOperationRequest request) => before.Admin.PostAsJsonAsync("/" + StockOperationRoutes.Of(kind), request, Ct);
    }

    /// <summary>"Ayır" moves the goods of the shelf; an order names no shelf at all.</summary>
    [Theory]
    [InlineData(CustomerOrderType.Reservation, MovementRules.CrossBranchMessage)]
    [InlineData(CustomerOrderType.Order, CustomerOrderService.NoShelfMessage)]
    public async Task A_reservation_or_an_order_that_names_a_shelf_of_the_location_before_is_not_written(CustomerOrderType type, string message)
    {
        var (before, now, line) = await StartAsync();
        line.FromBin = before.Bin("AA01");
        var customer = await before.Admin.CreatePartyAsync(isSupplier: false);
        var form = StockOperationTestData.Reservation(now, customer.Id, line.ToOrderLine(mayPrice: false)) with { Type = type };
        var written = await CountAsync();

        using var refused = await before.Admin.ReserveAsync(form);
        Assert.Equal(("lines[0].fromBinId", message), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Equal(written, await CountAsync());

        if (type == CustomerOrderType.Reservation)
        {
            await before.Admin.ReservedAsync(form with { BranchId = before.Branch.Id });
        }

        async Task<(int Movements, int Orders)> CountAsync() => (await before.MovementCountAsync(), await before.InventoryAsync(db => db.CustomerOrders.CountAsync(Ct)));
    }

    /// <summary>A card with goods on a shelf and in Hasarlı of both locations, and the line of a form with one piece of it.</summary>
    private async Task<(StockWorld Before, StockWorld Now, OperationLineModel Line)> StartAsync()
    {
        var before = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var now = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await before.BearingAsync()).Id;
        var batch = Guid.Empty;
        foreach (var world in new[] { now, before })
        {
            batch = (await world.ReceiveAsync(product, "AA01", 5, condition: world.Boxed)).Lines[0].BatchId;
            await world.Admin.OperatedAsync(
                "/stock/damaged", new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product, 2)], world.Branch.Id));
        }

        return (before, now, new OperationLineModel
        {
            Product = await before.Admin.GetFromJsonAsync<ProductStockForm>($"/api/stock/products/{product}/form", Ct),
            Quantity = 1, ChooseBin = true, FromBatchId = batch, FromConditionId = before.Boxed, ToConditionId = before.Open,
        });
    }

    private static async Task<Guid?> ReasonAsync(StockWorld world, StockOperationKind kind)
    {
        StockReasonScope? scope = kind switch
        {
            StockOperationKind.Waste => StockReasonScope.Waste,
            StockOperationKind.Adjustment => StockReasonScope.Adjustment,
            StockOperationKind.Correction => StockReasonScope.Correction,
            _ => null,
        };
        return scope is null ? null : (await world.Admin.GetFromJsonAsync<List<StockReasonInfo>>($"/api/stock/reasons?scope={scope}", Ct))!.First(r => !r.RequiresNote).Id;
    }
}
