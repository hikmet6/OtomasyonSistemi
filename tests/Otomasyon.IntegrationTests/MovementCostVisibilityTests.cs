using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Who sees which price in Hareket Geçmişi (issue 15, K2): the purchase price and the batch's cost with
/// <c>Inventory.Cost.View</c> only, the sale price with <c>Inventory.Price.View</c> only; without them the names are not
/// in the answer at all. A reversal's line carries no price, and the Liste none for anybody.
/// </summary>
public sealed class MovementCostVisibilityTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] PriceNames = ["purchasePrice", "unitCost", "salePrice", "currency"];

    [Fact]
    public async Task Prices_go_only_to_the_holders_of_their_permissions()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receipt = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(grease.Id, 10, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(12.5m))]));
        var sale = await world.SellAsync(grease.Id, "AA01", 2, customer.Id, 2.1m);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale,
            [new PostingLine(grease.Id, 1, From: new StockSource(null, world.Bin("AA01").Id), Price: new LinePrice(3m, "USD", 32.4m))], PartyId: customer.Id));
        var plain = await world.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        var cost = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.CostView], BranchAccessLevel.View);
        var price = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.PriceView], BranchAccessLevel.View);
        var lines = $"/reports/movement-lines?productId={grease.Id}";

        foreach (var url in new[] { lines, $"/reports/movements/{receipt.MovementId}", $"/reports/movements/{sale.MovementId}" })
        {
            var text = await plain.TextAsync(url);
            Assert.DoesNotContain(PriceNames, name => text.Contains($"\"{name}\"", StringComparison.Ordinal));
        }

        var costText = await cost.TextAsync(lines);
        var priceText = await price.TextAsync(lines);
        Assert.DoesNotContain("\"salePrice\"", costText, StringComparison.Ordinal);
        Assert.DoesNotContain("\"purchasePrice\"", priceText, StringComparison.Ordinal);
        Assert.DoesNotContain("\"unitCost\"", priceText, StringComparison.Ordinal);

        var costLines = (await cost.MovementLinesAsync($"?productId={grease.Id}")).Items;
        var bought = costLines.Single(l => l.MovementId == receipt.MovementId);
        Assert.Equal(new ReportPrice(12.5m, "TRY", null), bought.PurchasePrice);
        Assert.Equal(12.5m, bought.UnitCost!.Amount);
        Assert.Equal(12.5m, costLines.Single(l => l.MovementId == sale.MovementId).UnitCost!.Amount);
        Assert.All(costLines.Where(l => l.MovementId != receipt.MovementId), l => Assert.Null(l.PurchasePrice));

        var priceLines = (await price.MovementLinesAsync($"?productId={grease.Id}&kind=Sale")).Items;
        Assert.Equal([new ReportPrice(3m, "USD", 32.4m), new ReportPrice(2.1m, "TRY", null)], priceLines.Select(l => l.SalePrice));
    }

    [Fact]
    public async Task A_reversals_line_an_opening_and_the_list_carry_no_price()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(grease.Id, 10, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(12.5m))]));
        var reversal = (await world.ReverseAsync(receipt.MovementId, "Yanlış girildi")).Posted!;
        var opening = await world.OpeningAsync(grease.Id, "AA01", 2);

        var reversed = Assert.Single((await world.Admin.MovementAsync(reversal.MovementId)).Lines);
        var opened = (await world.Admin.MovementAsync(opening.MovementId)).Lines;
        var list = await world.Admin.TextAsync($"/reports/movements?productId={grease.Id}");

        Assert.Equal((null, null, null), (reversed.PurchasePrice, reversed.UnitCost, reversed.SalePrice));
        Assert.All(opened, l => Assert.Equal((null, null), (l.PurchasePrice, l.UnitCost)));
        Assert.DoesNotContain(PriceNames, name => list.Contains($"\"{name}\"", StringComparison.Ordinal));
        Assert.NotNull(Assert.Single((await world.Admin.MovementAsync(receipt.MovementId)).Lines).PurchasePrice);
    }
}
