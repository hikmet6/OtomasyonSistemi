using System.Net;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Raf İçeriği (issue 15, step 5): what stands in one bin, in the bins of a shelf letter (<c>A</c>: A01 and A-01, not
/// AB01) or in an area, the bins in shelf order; a location is required and must be the user's (K1); a bin under count
/// still shows its quantity (12, default 8).
/// </summary>
public sealed class BinContentsReportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task A_bin_a_shelf_letter_and_an_area_give_their_contents_in_shelf_order()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A02", "A-01", "AB01", "A01", "B01");
        var one = await world.GreaseAsync();
        var two = await world.GreaseAsync();
        foreach (var code in new[] { "A02", "A-01", "AB01", "A01", "B01" })
        {
            await world.ReceiveAsync(one.Id, code, 1);
        }

        await world.ReceiveAsync(two.Id, "A01", 3);
        await world.ReceiveIncomingAsync(two.Id, 4);
        var at = $"?branchId={world.Branch.Id}";

        var letter = await world.Admin.BinContentsReportAsync(at + "&prefix=a");
        var bin = await world.Admin.BinContentsReportAsync($"{at}&binId={world.Bin("A01").Id}");
        var incoming = await world.Admin.BinContentsReportAsync(at + "&binKind=Incoming");
        var all = await world.Admin.BinContentsReportAsync(at);

        Assert.Equal(["A-01", "A01", "A01", "A02"], letter.Items.Select(r => r.BinCode).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(letter.Items, r => r.BinCode == "AB01");
        Assert.Equal(4, letter.Total);
        Assert.Equal(new[] { one.Id, two.Id }.Order(), bin.Items.Select(r => r.ProductId).Order());
        Assert.Equal([3m], bin.Items.Where(r => r.ProductId == two.Id).Select(r => r.Quantity));
        Assert.Equal(("Gelenler", 4m), (Assert.Single(incoming.Items).Place, incoming.Items[0].Quantity));
        var shelves = all.Items.Where(r => r.BinKind == (int)BinKind.Shelf).Select(r => r.BinCode).Distinct().ToList();
        Assert.Equal(world.Bins.Values.Where(b => b.Kind == BinKind.Shelf).OrderBy(b => Otomasyon.SharedKernel.NaturalCode.SortKey(b.Code), StringComparer.Ordinal).Select(b => b.Code), shelves);
        Assert.Equal(7, all.Total);
    }

    [Fact]
    public async Task The_location_is_required_and_must_be_the_users()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var reader = await world.OperatorAsync([InventoryPermissions.StockView], BranchAccessLevel.View);

        var missing = await reader.RefusedAsync("/reports/bin-contents");
        var refused = await reader.RefusedAsync($"/reports/bin-contents?branchId={other.Branch.Id}");

        Assert.Equal((HttpStatusCode.BadRequest, "branchId"), (missing.Status, missing.Field));
        Assert.Equal((HttpStatusCode.Forbidden, "Bu lokasyonun stoğuna erişiminiz yok."), (refused.Status, refused.Message));
        Assert.Empty((await reader.BinContentsReportAsync($"?branchId={world.Branch.Id}&binId={other.Bin("BB01").Id}")).Items);
        Assert.Equal((HttpStatusCode.BadRequest, "prefix", "Raf harfi yalnız A-Z harflerinden oluşur (ör. A)."),
            await reader.RefusedAsync($"/reports/bin-contents?branchId={world.Branch.Id}&prefix=A1"));
    }

    [Fact]
    public async Task A_bin_under_count_still_shows_its_quantity_and_an_untracked_card_its_condition_name()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 5);
        await world.SetCountLockAsync("AA01", Guid.NewGuid());

        var contents = await world.Admin.BinContentsReportAsync($"?branchId={world.Branch.Id}&binId={world.Bin("AA01").Id}");
        var status = await world.Admin.StockStatusAsync($"?productId={grease.Id}");

        Assert.Equal((5m, "Belirtilmemiş"), (Assert.Single(contents.Items).Quantity, contents.Items[0].Condition));
        Assert.Equal("Belirtilmemiş", Assert.Single((await world.Admin.StockBalancesAsync($"?productId={grease.Id}")).Items).Condition);
        Assert.Equal(5m, Assert.Single(status.Items).Shelf);
    }
}
