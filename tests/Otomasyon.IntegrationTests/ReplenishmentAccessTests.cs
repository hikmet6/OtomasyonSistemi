using System.Net;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Replenishment;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-07, K6 and K9: who may read the suggestion and the min/max report, and of which locations.</summary>
public sealed class ReplenishmentAccessTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Both = [TransferPermissions.Create, InventoryPermissions.StockView];

    private static readonly string[] Everything = [.. Both, TransferPermissions.View, InventoryPermissions.StockExport];

    private static async Task<HttpClient> UserAsync(TransferRoute route, string[] permissions, BranchAccessLevel? source, BranchAccessLevel? target)
    {
        List<UserBranchAccessEntry> access = [];
        if (source is { } from)
        {
            access.Add(new(route.Source.Branch.Id, from));
        }

        if (target is { } to)
        {
            access.Add(new(route.Target.Branch.Id, to));
        }

        return (await InventoryTestData.UserAsync(
            route.Source.Factory, route.Source.Admin, "ikmal." + Guid.NewGuid().ToString("N")[..8], permissions, [.. access])).Client;
    }

    [Fact]
    public async Task The_suggestion_asks_for_both_permissions()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var url = ReplenishmentTestData.Url(route.Source.Branch.Id, route.Target.Branch.Id);
        foreach (var key in Both)
        {
            using var one = await UserAsync(route, [key], BranchAccessLevel.Operate, BranchAccessLevel.View);
            Assert.Equal(HttpStatusCode.Forbidden, (await one.RefusedAsync(url)).Status);
        }

        using var user = await UserAsync(route, Both, BranchAccessLevel.Operate, BranchAccessLevel.View);
        Assert.Empty((await route.SuggestedAsync(client: user)).Items);
    }

    [Fact]
    public async Task The_caller_works_at_the_sender_and_sees_the_receiver()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var url = ReplenishmentTestData.Url(route.Source.Branch.Id, route.Target.Branch.Id);
        using var looking = await UserAsync(route, Both, BranchAccessLevel.View, BranchAccessLevel.Operate);
        using var blind = await UserAsync(route, Both, BranchAccessLevel.Operate, null);

        Assert.Equal((HttpStatusCode.Forbidden, null, TransferService.NoOperateMessage), await looking.RefusedAsync(url));
        Assert.Equal((HttpStatusCode.Forbidden, null, ReplenishmentService.NoTargetMessage), await blind.RefusedAsync(url));
    }

    [Fact]
    public async Task The_report_shows_only_the_locations_the_caller_sees()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var card = await route.Source.LeveledAsync(route.Source.Branch.Id, 5, null);
        await route.Source.SavedAgainAsync(card.Id, true, new(route.Source.Branch.Id, 5, null), new(route.Target.Branch.Id, 5, null));
        using var user = await UserAsync(route, [InventoryPermissions.StockView], BranchAccessLevel.View, null);
        using var nobody = await UserAsync(route, Everything.Where(p => p != InventoryPermissions.StockView).ToArray(), BranchAccessLevel.Operate, BranchAccessLevel.Operate);

        var list = await user.MinMaxAsync();
        Assert.Equal((route.Source.Branch.Id, 1, 1), (Assert.Single(list.Items).BranchId, list.Total, list.Below));
        Assert.Equal((HttpStatusCode.Forbidden, null, ReplenishmentService.NoAccessMessage), await user.RefusedAsync($"/replenishment/levels?branchId={route.Target.Branch.Id}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.RefusedAsync("/replenishment/levels")).Status);
    }

    [Fact]
    public async Task Two_locations_and_a_long_enough_code_are_asked_for()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (admin, source, target) = (route.Source.Admin, route.Source.Branch.Id, route.Target.Branch.Id);

        Assert.Equal((HttpStatusCode.BadRequest, "targetBranchId", TransferService.SameBranchMessage), await admin.RefusedAsync(ReplenishmentTestData.Url(source, source)));
        Assert.Equal((HttpStatusCode.BadRequest, "sourceBranchId"), Field(await admin.RefusedAsync(ReplenishmentTestData.Url(Guid.NewGuid(), target))));
        Assert.Equal((HttpStatusCode.BadRequest, "targetBranchId"), Field(await admin.RefusedAsync(ReplenishmentTestData.Url(source, Guid.NewGuid()))));
        Assert.Equal((HttpStatusCode.BadRequest, "q", ReplenishmentService.ShortTextMessage), await admin.RefusedAsync(ReplenishmentTestData.Url(source, target, "a")));

        static (HttpStatusCode, string?) Field((HttpStatusCode Status, string? Field, string? Message) refused) => (refused.Status, refused.Field);
    }
}
