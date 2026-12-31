using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// <c>POST /api/dev/stock/seed</c> (issue 08): writes the acceptance stock at DEPO1 in development, the same again on a
/// second call, only for an administrator, and does not exist outside development.
/// </summary>
public sealed class DevSeedEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_seed_writes_the_acceptance_stock_once_and_a_second_call_changes_nothing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var depot = await InventoryTestData.CreateBranchAsync(admin, DevStockSeedEndpoints.BranchCode, hasReservedArea: true);
        foreach (var shelf in new[] { "AA01", "AA02", "AA03", "AA04", "AA05" })
        {
            await InventoryTestData.CreateBinAsync(admin, depot.Id, shelf);
        }

        var other = await InventoryTestData.CreateBranchAsync(admin, "MAGAZA", hasReservedArea: true);
        await InventoryTestData.CreateBinAsync(admin, other.Id, "M01");
        var bearings = await admin.BearingsAsync();
        var main = await admin.CreateProductAsync((await admin.CreateSetupAsync("RLM")).ProductRequest("6204-2RSH"));
        var ors = await bearings.CardAsync("ORS", "6204 2RS");
        await bearings.CardAsync("Koyo", "6204-2RS");
        await bearings.CardAsync("SKF", "6204-2Z");
        var contactless = await bearings.CardAsync("SKF", "6204-2RSL");
        var empty = await bearings.CardAsync("NSK", "6204DDU");
        Assert.Equal("RLM-000001", main.InternalCode);

        var first = await SeedAsync(admin);
        var second = await SeedAsync(admin);
        var levels = await LevelsAsync(main.Id, ors.Id, contactless.Id, empty.Id);

        Assert.Contains(first.Skipped, s => s.Contains("6806", StringComparison.Ordinal));
        Assert.All(second.Written, w => Assert.EndsWith("(önceden yazılmıştı)", w, StringComparison.Ordinal));
        Assert.Equal(first.Written.Count, second.Written.Count);
        var depotLevel = levels[main.Id].Branches.Single();
        Assert.Equal((depot.Id, 12m, 3m, 2m, 1m), (depotLevel.BranchId, depotLevel.Available, depotLevel.Incoming, depotLevel.Reserved, depotLevel.Damaged));
        Assert.Equal(7m, levels[ors.Id].Branches.Single().Available);
        Assert.Equal((other.Id, 3m), (levels[contactless.Id].Branches.Single().BranchId, levels[contactless.Id].Branches.Single().Available));
        Assert.False(levels.ContainsKey(empty.Id));
        var aa01 = (await InventoryTestData.ListAsync(admin, depot.Id)).Single(b => b.Code == "AA01");
        var contents = (await admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{aa01.Id}/contents", Ct))!;
        Assert.True(contents.Rows.Select(r => r.ProductId).Distinct().Count() >= 3);
    }

    [Fact]
    public async Task Without_the_bins_manage_permission_the_seed_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(admin, "tohum.yasak", InventoryPermissions.StockView, CatalogPermissions.ProductsView);
        using var user = client;

        using var response = await user.PostAsync("/api/dev/stock/seed", null, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_branch_manager_who_manages_bins_may_not_seed()
    {
        // Review 08 fix round R9: the seed writes stock, so managing bins is not enough; only who may manage roles (the
        // administrator, of the starting roles) may run it.
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(
            admin, "tohum.sube", InventoryPermissions.BinsManage, InventoryPermissions.BinsView, InventoryPermissions.StockView);
        using var user = client;

        using var response = await user.PostAsync("/api/dev/stock/seed", null, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<IReadOnlyDictionary<Guid, ProductStockLevels>> LevelsAsync(params Guid[] ids)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var me = (await admin.GetFromJsonAsync<Otomasyon.Modules.Identity.Contracts.CurrentUserResponse>("/api/auth/me", Ct))!;
        return await AsUser.RunAsync(factory, me.Id, services => services.GetRequiredService<IStockAvailability>().GetAsync(ids, Ct));
    }

    private static async Task<DevStockSeedResult> SeedAsync(HttpClient admin)
    {
        using var response = await admin.PostAsync("/api/dev/stock/seed", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DevStockSeedResult>(Ct))!;
    }
}

/// <summary>Outside development the seed endpoint is not mapped at all.</summary>
public sealed class DevSeedOutsideDevelopmentTests(SiteApiFactory factory) : IClassFixture<SiteApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Outside_development_the_seed_does_not_exist()
    {
        using var client = SiteApiFactory.PlainClient();
        using var login = await client.SendAsync(factory.ProxiedLogin(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct);
        var cookies = SiteApiFactory.CookiesOf(login);

        using var me = await SendAsync(HttpMethod.Get, "/api/auth/me");
        using var seed = await SendAsync(HttpMethod.Post, "/api/dev/stock/seed");

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, seed.StatusCode);

        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path)
        {
            using var request = factory.Proxied(method, path);
            request.Headers.Add("Cookie", cookies);
            return await client.SendAsync(request, Ct);
        }
    }
}
