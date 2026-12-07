using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Who may search and what the answer shows (issue 08): <c>Catalog.Products.View</c> for both endpoints, prices only with
/// <c>Inventory.Price.View</c>, never a cost or a party field, and a permission given only on the phone works only there.
/// </summary>
public sealed class SearchPermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_the_card_view_permission_both_endpoints_are_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, nobody) = await factory.SignedInWithAsync(admin, "arama.yasak", InventoryPermissions.StockView);
        using var client = nobody;

        using var search = await client.GetAsync("/api/search?q=6204", Ct);
        using var resolve = await client.GetAsync("/api/search/resolve?code=6204", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, search.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, resolve.StatusCode);
    }

    [Fact]
    public async Task The_price_only_with_its_permission_and_no_cost_or_party_field_ever()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateProductAsync(setup.ProductRequest("PRM-6204") with { ListPrice = 125.5m, Currency = "TRY" });
        var (_, warehouse) = await factory.SignedInWithAsync(admin, "arama.depo", CatalogPermissions.ProductsView);
        var (_, sales) = await factory.SignedInWithAsync(admin, "arama.satis", CatalogPermissions.ProductsView, CatalogPermissions.PriceView);
        using var warehouseClient = warehouse;
        using var salesClient = sales;

        var hidden = (await warehouse.GetFromJsonAsync<SearchResponse>("/api/search?q=PRM-6204", Ct))!;
        var shown = (await sales.GetFromJsonAsync<SearchResponse>("/api/search?q=PRM-6204", Ct))!;
        var raw = await sales.GetStringAsync("/api/search?q=PRM-6204", Ct);

        var hiddenCard = hidden.Groups.SelectMany(g => g.Layers).SelectMany(l => l.Cards).Single();
        var shownCard = shown.Groups.SelectMany(g => g.Layers).SelectMany(l => l.Cards).Single();
        Assert.Equal((null, null), (hiddenCard.ListPrice, hiddenCard.Currency));
        Assert.Equal((125.5m, "TRY"), (shownCard.ListPrice, shownCard.Currency));
        Assert.DoesNotContain("cost", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("supplier", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("party", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_view_permission_given_only_on_the_phone_works_only_from_the_phone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (user, client) = await factory.SignedInWithAsync(admin, "arama.telefon");
        using var userClient = client;
        using var grant = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
             new(CatalogPermissions.ProductsView, Channels.Phone, UserPermissionEffect.Grant)]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);

        using var computer = await client.GetAsync("/api/search?q=6204", Ct);
        using var phoneRequest = new HttpRequestMessage(HttpMethod.Get, "/api/search?q=6204");
        phoneRequest.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
        using var phone = await client.SendAsync(phoneRequest, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, computer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, phone.StatusCode);
    }

    [Fact]
    public async Task An_unknown_category_or_brand_is_a_validation_error()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var category = await admin.GetAsync($"/api/search?q=6204&categoryId={Guid.NewGuid()}", Ct);
        using var brand = await admin.GetAsync($"/api/search?q=6204&brandId={Guid.NewGuid()}", Ct);

        await BranchTests.AssertValidationAsync(category, "categoryId");
        await BranchTests.AssertValidationAsync(brand, "brandId");
    }
}
