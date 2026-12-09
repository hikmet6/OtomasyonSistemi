using System.Net;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The uncounted shelves (Sayılmamış raflar, issue 12): active shelves with stock that no approved count covered, in the
/// warehouse's walking order; empty shelves on request; "older than" brings back an old count; the progress counts the
/// stocked shelves whatever the filter; never a quantity.
/// </summary>
public sealed class UncountedBinsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stocked_shelf_never_counted_is_listed_until_a_count_is_approved()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA10", "AA2", "AA1", "AA3");
        var product = await world.BearingAsync();
        foreach (var shelf in new[] { "AA10", "AA2", "AA1" })
        {
            await world.ReceiveAsync(product.Id, shelf, 1);
        }

        var before = await world.Admin.UncountedAsync(world.Branch.Id);
        var done = await world.Admin.StartedAsync(world.Bin("AA2").Id);
        await world.SetCountStateAsync(done.Header.Id, CountStatus.Approved);
        var open = await world.Admin.StartedAsync(world.Bin("AA10").Id);
        var after = await world.Admin.UncountedAsync(world.Branch.Id);
        var withEmpty = await world.Admin.UncountedAsync(world.Branch.Id, "&includeEmpty=true");

        Assert.Equal(["AA1", "AA2", "AA10"], before.Items.Select(i => i.Code));
        Assert.Equal((3, 0), (before.ShelfTotal, before.CountedTotal));
        Assert.All(before.Items, i => Assert.True(i.HasStock && i.LastCountedAt is null && i.OpenCountCode is null));
        Assert.Equal(["AA1", "AA10"], after.Items.Select(i => i.Code));
        Assert.Equal((3, 1), (after.ShelfTotal, after.CountedTotal));
        Assert.Equal(open.Header.Code, after.Items.Single(i => i.Code == "AA10").OpenCountCode);
        Assert.Equal(["AA1", "AA3", "AA10"], withEmpty.Items.Select(i => i.Code));
        Assert.False(withEmpty.Items.Single(i => i.Code == "AA3").HasStock);
        Assert.Equal((3, 1), (withEmpty.ShelfTotal, withEmpty.CountedTotal));
    }

    [Fact]
    public async Task Older_than_brings_back_a_shelf_counted_long_ago_with_its_last_count()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 1);
        await world.ReceiveAsync(product.Id, "AA02", 1);
        var old = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.SetCountStateAsync(old.Header.Id, CountStatus.Approved, DateTimeOffset.UtcNow.AddDays(-40));
        var recent = await world.Admin.StartedAsync(world.Bin("AA02").Id);
        await world.SetCountStateAsync(recent.Header.Id, CountStatus.Approved, DateTimeOffset.UtcNow.AddDays(-10));
        var cancelled = await world.Admin.StartedAsync(world.Bin("AA02").Id);
        await world.SetCountStateAsync(cancelled.Header.Id, CountStatus.Cancelled);

        var never = await world.Admin.UncountedAsync(world.Branch.Id);
        var month = await world.Admin.UncountedAsync(world.Branch.Id, "&olderThanDays=30");
        var week = await world.Admin.UncountedAsync(world.Branch.Id, "&olderThanDays=7");

        Assert.Empty(never.Items);
        Assert.Equal((2, 2), (never.ShelfTotal, never.CountedTotal));
        var aa01 = Assert.Single(month.Items);
        Assert.Equal(("AA01", old.Header.Code), (aa01.Code, aa01.LastCountCode));
        Assert.NotNull(aa01.LastCountedAt);
        Assert.Equal(["AA01", "AA02"], week.Items.Select(i => i.Code));
        Assert.Equal(recent.Header.Code, week.Items[1].LastCountCode);
    }

    [Fact]
    public async Task A_passive_shelf_and_the_areas_are_not_listed_and_another_location_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 1);
        using (var passive = await InventoryTestData.PutBinAsync(world.Admin, world.Bin("AA02").Id, "AA02", null, isActive: false))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var viewer = await world.OperatorAsync([InventoryPermissions.CountsView], BranchAccessLevel.View);

        var list = await world.Admin.UncountedAsync(world.Branch.Id, "&includeEmpty=true");
        using var theirs = await viewer.GetAsync($"/api/counts/uncounted?branchId={other.Branch.Id}", Ct);
        using var noBranch = await viewer.GetAsync("/api/counts/uncounted", Ct);
        using var badDays = await viewer.GetAsync($"/api/counts/uncounted?branchId={world.Branch.Id}&olderThanDays=0", Ct);

        Assert.Equal(["AA01"], list.Items.Select(i => i.Code));
        Assert.Equal(HttpStatusCode.Forbidden, theirs.StatusCode);
        Assert.Equal("branchId", (await StockOperationTestData.FieldErrorAsync(noBranch)).Field);
        Assert.Equal("olderThanDays", (await StockOperationTestData.FieldErrorAsync(badDays)).Field);
    }
}
