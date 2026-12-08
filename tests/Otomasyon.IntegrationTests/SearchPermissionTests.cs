using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Search;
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

/// <summary>Both search endpoints are closed without a session (review 08 platform M5).</summary>
public sealed class SearchAnonymousTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task Without_a_session_both_endpoints_answer_401()
    {
        using var anonymous = factory.CreateClient();

        using var search = await anonymous.GetAsync("/api/search?q=6204", TestContext.Current.CancellationToken);
        using var resolve = await anonymous.GetAsync("/api/search/resolve?code=6204", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, search.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, resolve.StatusCode);
    }
}

/// <summary>
/// While the index is first built the search says so with 503 and its Turkish title; a bin label is still recognised,
/// as it needs no index (review 08 platform M5).
/// </summary>
public sealed class SearchNotReadyTests(SearchNotReadyTests.NotReadyApiFactory factory) : IClassFixture<SearchNotReadyTests.NotReadyApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_search_answers_503_until_the_index_is_built_but_a_bin_label_still_resolves()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var search = await admin.GetAsync("/api/search?q=6204", Ct);
        using var resolve = await admin.GetAsync("/api/search/resolve?code=6204", Ct);
        var label = await admin.GetFromJsonAsync<SearchResolveResult>($"/api/search/resolve?code={Uri.EscapeDataString("B:DEPO1:AA01")}", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, search.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resolve.StatusCode);
        var problem = await search.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(SearchEndpoints.NotReady, problem.GetProperty("title").GetString());
        Assert.Equal((SearchResolveKind.Bin, "DEPO1", "AA01"), (label!.Kind, label.BranchCode, label.BinCode));
    }

    /// <summary>The API with a search index that is never ready.</summary>
    public sealed class NotReadyApiFactory : OtomasyonApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<ICatalogSearchIndex, NeverReadyIndex>());
        }
    }

    private sealed class NeverReadyIndex : ICatalogSearchIndex
    {
        public bool IsReady => false;

        public Task<bool> WaitReadyAsync(TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task RebuildAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> CheckDriftAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

        public IReadOnlyList<string> Snapshot() => [];

        public Task WaitIdleAsync() => Task.CompletedTask;

        public T Read<T>(Func<SearchIndexData, T> read) => throw new InvalidOperationException("The index is not ready.");
    }
}
