using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The location picker of the Bins screen: the locations the caller may see, with their shelf counts.</summary>
public sealed class BinBranchSummaryTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Counts_shelves_only_and_active_shelves_apart()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "OZET-1", name: "Özet Depo");
        await CreateBinAsync(admin, branch.Id, "A1");
        await CreateBinAsync(admin, branch.Id, "A2");
        var passive = await CreateBinAsync(admin, branch.Id, "A3");
        using var deactivate = await PutBinAsync(admin, passive.Id, "A3", null, false);

        var summaries = await admin.GetFromJsonAsync<List<BinBranchSummary>>("/api/bins/branches", Ct);

        Assert.Equal(new BinBranchSummary(branch.Id, "OZET-1", "Özet Depo", true, 3, 2), summaries!.Single(s => s.BranchId == branch.Id));
    }

    [Fact]
    public async Task A_user_sees_only_the_locations_open_to_them_and_where_they_may_operate()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var operate = await CreateBranchAsync(admin, "OZET-I");
        var view = await CreateBranchAsync(admin, "OZET-G");
        var hidden = await CreateBranchAsync(admin, "OZET-H");
        var (_, user) = await UserAsync(factory, admin, "ozet.kisi", [InventoryPermissions.BinsView],
            new UserBranchAccessEntry(operate.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(view.Id, BranchAccessLevel.View));
        using var userClient = user;

        var summaries = await user.GetFromJsonAsync<List<BinBranchSummary>>("/api/bins/branches", Ct);
        var all = await admin.GetFromJsonAsync<List<BinBranchSummary>>("/api/bins/branches", Ct);

        Assert.Equal([("OZET-G", false), ("OZET-I", true)], summaries!.Select(s => (s.Code, s.CanOperate)));
        Assert.Contains(all!, s => s.BranchId == hidden.Id && s.CanOperate);
    }
}
