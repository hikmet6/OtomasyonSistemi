using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Tanımlar › Gerekçeler (issue 11): the list per scope, adding and editing, names unique per scope, and the permission.</summary>
public sealed class StockReasonTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_list_of_a_scope_shows_its_seeded_reasons_in_order_and_Diger_last()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var waste = await ListAsync(admin, "?scope=Waste");
        var all = await ListAsync(admin, string.Empty);

        // Another test of the class adds a reason of its own to the same database.
        string[] seeded = ["Kırık / hasarlı", "Paslanma / bozulma", "Kayıp", "Numune / deneme", "Diğer"];
        Assert.Equal(seeded, waste.Select(r => r.Name).Intersect(seeded));
        Assert.All(waste, r => Assert.Equal(StockReasonScope.Waste, r.Scope));
        Assert.True(waste[^1].RequiresNote);
        Assert.Equal(6, all.Select(r => r.Scope).Distinct().Count());
    }

    [Fact]
    public async Task A_new_reason_joins_its_scope_and_an_inactive_one_leaves_the_form_list_only()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var name = "Deneme " + Guid.NewGuid().ToString("N")[..6];

        var created = await CreateAsync(admin, new SaveStockReasonRequest(name, StockReasonScope.Correction, SortOrder: 15));
        Assert.Contains(await ListAsync(admin, "?scope=Correction"), r => r.Id == created.Id);
        Assert.DoesNotContain(await ListAsync(admin, "?scope=Waste"), r => r.Id == created.Id);

        using var retire = await admin.PutAsJsonAsync(
            $"/api/stock/reasons/{created.Id}", new SaveStockReasonRequest(name + " eski", StockReasonScope.Correction, SortOrder: 15, IsActive: false), Ct);
        Assert.Equal(HttpStatusCode.OK, retire.StatusCode);

        Assert.DoesNotContain(await ListAsync(admin, "?scope=Correction"), r => r.Id == created.Id);
        var kept = Assert.Single(await ListAsync(admin, "?scope=Correction&includeInactive=true"), r => r.Id == created.Id);
        Assert.Equal((name + " eski", false), (kept.Name, kept.IsActive));
    }

    [Fact]
    public async Task A_reasons_scope_stays_what_it_was_made_with()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var name = "Kapsam " + Guid.NewGuid().ToString("N")[..6];
        var created = await CreateAsync(admin, new SaveStockReasonRequest(name, StockReasonScope.Waste));

        using var moved = await admin.PutAsJsonAsync($"/api/stock/reasons/{created.Id}", new SaveStockReasonRequest(name, StockReasonScope.Adjustment), Ct);

        Assert.Equal(("scope", Otomasyon.Modules.Inventory.Operations.StockReasonWriter.ScopeFixedMessage), await StockOperationTestData.FieldErrorAsync(moved));
        Assert.Contains(await ListAsync(admin, "?scope=Waste"), r => r.Id == created.Id);
    }

    [Fact]
    public async Task A_name_is_unique_in_its_scope_whatever_the_case_but_may_repeat_in_another_scope()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var name = "Çift Ad " + Guid.NewGuid().ToString("N")[..6];
        await CreateAsync(admin, new SaveStockReasonRequest(name, StockReasonScope.Damage));

        using var twin = await admin.PostAsJsonAsync("/api/stock/reasons", new SaveStockReasonRequest(name.ToUpperInvariant(), StockReasonScope.Damage), Ct);
        using var elsewhere = await admin.PostAsJsonAsync("/api/stock/reasons", new SaveStockReasonRequest(name, StockReasonScope.Waste), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, twin.StatusCode);
        Assert.Contains("name", (await twin.Content.ReadFromJsonAsync<HttpValidationProblem>(Ct))!.Errors.Keys);
        Assert.Equal(HttpStatusCode.Created, elsewhere.StatusCode);
    }

    [Fact]
    public async Task A_wrong_field_is_named_and_an_unknown_reason_is_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var empty = await admin.PostAsJsonAsync("/api/stock/reasons", new SaveStockReasonRequest(" ", StockReasonScope.Waste), Ct);
        using var unknown = await admin.PutAsJsonAsync($"/api/stock/reasons/{Guid.NewGuid()}", new SaveStockReasonRequest("Yok", StockReasonScope.Waste), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Managing_reasons_needs_its_permission_and_reading_them_the_stock_view()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewerClient) = await factory.SignedInWithAsync(admin, "gerekce.gorur", InventoryPermissions.StockView);
        var (_, strangerClient) = await factory.SignedInWithAsync(admin, "gerekce.yabanci");
        using var viewer = viewerClient;
        using var stranger = strangerClient;

        using var create = await viewer.PostAsJsonAsync("/api/stock/reasons", new SaveStockReasonRequest("Yetkisiz", StockReasonScope.Waste), Ct);
        using var read = await viewer.GetAsync("/api/stock/reasons", Ct);
        using var hidden = await stranger.GetAsync("/api/stock/reasons", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
    }

    [Fact]
    public async Task Renaming_or_retiring_a_reason_leaves_the_text_of_a_movement_written_with_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 3);
        var name = "Düştü " + Guid.NewGuid().ToString("N")[..6];
        var reason = await CreateAsync(world.Admin, new SaveStockReasonRequest(name, StockReasonScope.Waste));
        var waste = await world.Admin.OperatedAsync("/stock/waste", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], world.Branch.Id, ReasonId: reason.Id, Note: "forklift"));

        using var rename = await world.Admin.PutAsJsonAsync(
            $"/api/stock/reasons/{reason.Id}", new SaveStockReasonRequest(name + " yeni", StockReasonScope.Waste, IsActive: false), Ct);
        using var retired = await world.Admin.OperateAsync("/stock/waste", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], world.Branch.Id, ReasonId: reason.Id));

        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal($"{name}: forklift", (await world.MovementAsync(waste.MovementId)).Reason);
        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(retired)).Field);
    }

    private static async Task<List<StockReasonInfo>> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons" + query, Ct))!;

    private static Task<StockReasonInfo> CreateAsync(HttpClient client, SaveStockReasonRequest request) =>
        client.PostAsync<StockReasonInfo>("/api/stock/reasons", request);

    private sealed record HttpValidationProblem(Dictionary<string, string[]> Errors);
}
