using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stock of <c>GET /api/search</c> (issue 08): read with the real stock module, sorted by in stock at the chosen
/// location, elsewhere, none; only the locations the caller sees; no stock column without the permission.
/// </summary>
public sealed class SearchStockTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cards_in_stock_at_the_chosen_location_come_first_then_those_elsewhere()
    {
        var (world, other, cards) = await ArrangeAsync();

        var here = await SearchAsync(world.Admin, cards.Category, world.Branch.Id);
        var there = await SearchAsync(world.Admin, cards.Category, other.Branch.Id);
        var nowhere = await SearchAsync(world.Admin, cards.Category, null);

        Assert.True(here.StockVisible);
        Assert.Equal(["6204LLU", "6204-2RSH", "6204 2RS"], Exact(here).Select(c => c.Designation));
        Assert.Equal(["6204-2RSH", "6204LLU", "6204 2RS"], Exact(there).Select(c => c.Designation));
        Assert.Equal(["6204-2RSH", "6204LLU", "6204 2RS"], Exact(nowhere).Select(c => c.Designation));
        var stocked = Exact(here)[0].Stock!.Branches.Single();
        Assert.Equal((world.Branch.Id, 5m, 3m), (stocked.BranchId, stocked.Available, stocked.Incoming));
        Assert.Null(Exact(here)[2].Stock);
    }

    [Fact]
    public async Task A_card_whose_goods_are_all_allocated_sorts_as_one_without_stock()
    {
        var (world, _, cards) = await ArrangeAsync();
        var first = Exact(await SearchAsync(world.Admin, cards.Category, world.Branch.Id))[0];
        await world.WriteOrderAsync(first.Id, 5, 5);

        var here = await SearchAsync(world.Admin, cards.Category, world.Branch.Id);

        Assert.Equal(["6204-2RSH", "6204 2RS", "6204LLU"], Exact(here).Select(c => c.Designation));
        var stock = Exact(here)[2].Stock!.Branches.Single();
        Assert.Equal((0m, 5m, 3m), (stock.Available, stock.Allocated, stock.Incoming));
    }

    [Fact]
    public async Task Without_the_stock_permission_there_is_no_stock_column_and_the_order_does_not_change()
    {
        var (world, _, cards) = await ArrangeAsync();
        var (_, client) = await InventoryTestData.UserAsync(
            factory, world.Admin, "arama.stoksuz", [CatalogPermissions.ProductsView], new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        using (client)
        {
            var answer = await SearchAsync(client, cards.Category, null);

            Assert.False(answer.StockVisible);
            Assert.Equal(["6204 2RS", "6204-2RSH", "6204LLU"], Exact(answer).Select(c => c.Designation));
            Assert.All(Exact(answer), c => Assert.Null(c.Stock));
            Assert.All(Exact(answer), c => Assert.Null(c.ListPrice));
        }
    }

    [Fact]
    public async Task Only_the_locations_the_caller_sees_count_and_another_location_is_refused()
    {
        var (world, other, cards) = await ArrangeAsync();
        var (_, client) = await InventoryTestData.UserAsync(
            factory, world.Admin, "arama.depocu", [CatalogPermissions.ProductsView, InventoryPermissions.StockView],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        using (client)
        {
            var answer = await SearchAsync(client, cards.Category, null);
            using var refused = await client.GetAsync($"/api/search?q=6204%202RS&branchId={other.Branch.Id}", Ct);
            using var unknown = await client.GetAsync($"/api/search?q=6204%202RS&branchId={Guid.NewGuid()}", Ct);

            Assert.True(answer.StockVisible);
            Assert.Equal(["6204LLU", "6204 2RS", "6204-2RSH"], Exact(answer).Select(c => c.Designation));
            Assert.Null(Exact(answer)[2].Stock);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        }
    }

    private async Task<(StockWorld World, StockWorld Other, Cards Cards)> ArrangeAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var bearings = await world.Admin.BearingsAsync();
        await bearings.CardAsync("FAG", "6204 2RS");
        var skf = await bearings.CardAsync("SKF", "6204-2RSH");
        var ntn = await bearings.CardAsync("NTN", "6204LLU");
        await world.ReceiveAsync(ntn.Id, "A-01", 2);
        await world.ReceiveAsync(ntn.Id, BinAreas.IncomingCode, 3);
        await other.ReceiveAsync(skf.Id, "B-01", 4);
        return (world, other, new Cards(bearings.Setup.Category.Id));
    }

    private static async Task<SearchResponse> SearchAsync(HttpClient client, Guid categoryId, Guid? branchId)
    {
        var url = $"/api/search?q=6204%202RS&categoryId={categoryId}" + (branchId is { } branch ? $"&branchId={branch}" : string.Empty);
        return (await client.GetFromJsonAsync<SearchResponse>(url, Ct))!;
    }

    private static IReadOnlyList<SearchCard> Exact(SearchResponse answer) =>
        answer.Groups.Single(g => g.Reading is not null).Layers.Single(l => l.Layer == SearchLayer.Exact).Cards;

    private sealed record Cards(Guid Category);
}
