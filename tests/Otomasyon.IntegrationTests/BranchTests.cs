using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class BranchTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_store_and_a_warehouse_can_be_defined_and_listed()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var store = await CreateAsync(admin, new("magaza", "Mağaza (Merkez)", BranchType.Store, ["192.168.1.0/24"], HasReservedArea: true));
        var warehouse = await CreateAsync(admin, new("depo1", "Depo 1", BranchType.Warehouse));
        var list = await admin.GetFromJsonAsync<List<BranchInfo>>("/api/branches", Ct);

        Assert.Equal("MAGAZA", store.Code);
        Assert.Equal(BranchType.Store, store.Type);
        Assert.Equal(["192.168.1.0/24"], store.AllowedIpRanges);
        Assert.True(store.HasReservedArea);
        Assert.Equal(BranchType.Warehouse, warehouse.Type);
        Assert.Empty(warehouse.AllowedIpRanges);
        Assert.False(warehouse.HasReservedArea);
        Assert.Contains(list!, b => b.Id == store.Id && b.Name == "Mağaza (Merkez)");
        Assert.Contains(list!, b => b.Id == warehouse.Id && b.Name == "Depo 1");
    }

    [Fact]
    public async Task A_code_is_uppercased_with_the_invariant_culture_and_must_be_unique()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var first = await CreateAsync(admin, new("ilk-sube", "İlk", BranchType.Store));
        using var duplicate = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("ILK-SUBE", "Başka", BranchType.Store), Ct);

        // Turkish culture would turn the i into İ.
        Assert.Equal("ILK-SUBE", first.Code);
        await AssertValidationAsync(duplicate, "code");
    }

    [Fact]
    public async Task Two_simultaneous_creations_of_the_same_code_give_one_created_and_one_validation_error()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var request = new CreateBranchRequest("YARIS-1", "Yarış", BranchType.Store);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => admin.PostAsJsonAsync("/api/branches", request, Ct)));
        var statuses = responses.Select(r => r.StatusCode).ToList();
        foreach (var r in responses)
        {
            r.Dispose();
        }

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.DoesNotContain(HttpStatusCode.InternalServerError, statuses);
        Assert.Equal(7, statuses.Count(s => s == HttpStatusCode.BadRequest));
    }

    [Theory]
    [InlineData("", "Ad", "code")]
    [InlineData("A B", "Ad", "code")]
    [InlineData("ÇARŞI", "Ad", "code")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "Ad", "code")]
    [InlineData("GECERLI1", "  ", "name")]
    public async Task An_invalid_code_or_name_is_refused(string code, string name, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest(code, name, BranchType.Store), Ct);

        await AssertValidationAsync(response, field);
    }

    [Fact]
    public async Task An_unknown_type_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("TIPSIZ", "Tipsiz", (BranchType)9), Ct);

        await AssertValidationAsync(response, "type");
    }

    [Theory]
    [InlineData("192.168.1.0/33")]
    [InlineData("300.1.1.1")]
    [InlineData("abc")]
    [InlineData("192.168.1.5/24")]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0/0")]
    [InlineData("::1")]
    public async Task An_invalid_ip_range_is_refused(string range)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync(
            "/api/branches", new CreateBranchRequest("IPHATA", "Ip hata", BranchType.Store, [range]), Ct);

        await AssertValidationAsync(response, "allowedIpRanges");
    }

    [Fact]
    public async Task A_single_address_and_an_ipv6_range_are_valid_ip_ranges()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var branch = await CreateAsync(admin, new("IPLER", "Ipler", BranchType.Store, ["203.0.113.7", "2001:db8::/32"]));

        Assert.Equal(["203.0.113.7", "2001:db8::/32"], branch.AllowedIpRanges);
    }

    [Fact]
    public async Task A_location_changes_its_name_type_ranges_and_reserved_area_but_not_its_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateAsync(admin, new("DEGISEN", "Eski ad", BranchType.Warehouse));

        using var update = await admin.PutAsJsonAsync(
            $"/api/branches/{branch.Id}", new UpdateBranchRequest("Yeni ad", BranchType.Store, ["10.0.0.0/8"], HasReservedArea: true), Ct);
        var updated = await update.Content.ReadFromJsonAsync<BranchInfo>(Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("DEGISEN", updated!.Code);
        Assert.Equal("Yeni ad", updated.Name);
        Assert.Equal(BranchType.Store, updated.Type);
        Assert.Equal(["10.0.0.0/8"], updated.AllowedIpRanges);
        Assert.True(updated.HasReservedArea);
    }

    [Fact]
    public async Task Updating_an_unknown_location_is_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PutAsJsonAsync(
            $"/api/branches/{Guid.NewGuid()}", new UpdateBranchRequest("Ad", BranchType.Store), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Viewing_needs_the_view_permission_and_changing_needs_the_manage_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "lokasyon.gorur", OrganizationPermissions.BranchesView);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "lokasyon.hicbir");
        using var viewerClient = viewer;
        using var nobodyClient = nobody;

        using var viewerList = await viewer.GetAsync("/api/branches", Ct);
        using var viewerCreate = await viewer.PostAsJsonAsync("/api/branches", new CreateBranchRequest("IZINSIZ", "İzinsiz", BranchType.Store), Ct);
        using var nobodyList = await nobody.GetAsync("/api/branches", Ct);

        Assert.Equal(HttpStatusCode.OK, viewerList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerCreate.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nobodyList.StatusCode);
    }

    [Fact]
    public async Task Only_whoever_manages_locations_sees_their_ip_ranges()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateAsync(admin, new("ARALIK-GIZLI", "Aralık Gizli", BranchType.Store, ["10.20.30.0/24"]));
        using var viewer = (await factory.SignedInWithAsync(admin, "aralik.gormez", OrganizationPermissions.BranchesView)).Client;
        using var manager = (await factory.SignedInWithAsync(
            admin, "aralik.gorur", OrganizationPermissions.BranchesView, OrganizationPermissions.BranchesManage)).Client;

        var asViewer = (await viewer.GetFromJsonAsync<List<BranchInfo>>("/api/branches", Ct))!.Single(b => b.Id == branch.Id);
        var asManager = (await manager.GetFromJsonAsync<List<BranchInfo>>("/api/branches", Ct))!.Single(b => b.Id == branch.Id);
        using var update = await manager.PutAsJsonAsync(
            $"/api/branches/{branch.Id}", new UpdateBranchRequest("Aralık Gizli", BranchType.Store, ["10.20.31.0/24"]), Ct);
        var updated = (await update.Content.ReadFromJsonAsync<BranchInfo>(Ct))!;

        Assert.Equal(("ARALIK-GIZLI", "Aralık Gizli"), (asViewer.Code, asViewer.Name));
        Assert.Empty(asViewer.AllowedIpRanges);
        Assert.Equal(["10.20.30.0/24"], asManager.AllowedIpRanges);
        Assert.Equal(["10.20.31.0/24"], updated.AllowedIpRanges);
    }

    private static async Task<BranchInfo> CreateAsync(HttpClient admin, CreateBranchRequest request)
    {
        using var response = await admin.PostAsJsonAsync("/api/branches", request, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BranchInfo>(Ct))!;
    }

    internal static async Task AssertValidationAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var errors = problem.RootElement.GetProperty("errors");
        Assert.True(
            errors.EnumerateObject().Any(e => string.Equals(e.Name, field, StringComparison.OrdinalIgnoreCase)),
            $"Expected a validation error for '{field}' but got: {errors}");
    }
}
