using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Who sees and who changes the equivalence tables (owner ruling S7: the keys are separate, roles can change).</summary>
public sealed class EquivalencePermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] ViewRoutes =
    [
        "/api/affixes", "/api/affixes/undefined", "/api/equivalence/classes", "/api/equivalence/class-relations", "/api/equivalence/base-aliases",
        "/api/equivalence/base-rules", "/api/equivalence/overrides", "/api/equivalence/groups", "/api/equivalence/status", "/api/equivalence/default-groups",
    ];

    [Fact]
    public async Task Without_the_view_permission_the_tables_are_closed()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, warehouse) = await factory.SignedInWithAsync(admin, "esdegerlik-yok", CatalogPermissions.ProductsView);

        foreach (var route in ViewRoutes)
        {
            using var response = await warehouse.GetAsync(route, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{route}: {response.StatusCode}");
        }

        warehouse.Dispose();
    }

    [Fact]
    public async Task The_view_permission_reads_everything_and_changes_nothing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "esdegerlik-goren-2", CatalogPermissions.EquivalenceView);

        foreach (var route in ViewRoutes.Append($"/api/equivalence/parse?categoryId={setup.Category.Id}&designation=6204"))
        {
            using var response = await viewer.GetAsync(route, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{route}: {response.StatusCode}");
        }

        await AssertForbiddenAsync(viewer, "/api/equivalence/class-relations", new SaveClassRelationRequest("A", "B"));
        await AssertForbiddenAsync(viewer, "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "1", "2", BaseCodeAliasKind.Full));
        await AssertForbiddenAsync(viewer, "/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(setup.Category.Id, "1#", "2#"));
        await AssertForbiddenAsync(viewer, "/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(Guid.NewGuid(), Guid.NewGuid(), EquivalenceOverrideKind.Equivalent));
        await AssertForbiddenAsync(viewer, "/api/equivalence/groups", new SaveEquivalenceGroupRequest("G"));
        viewer.Dispose();
    }

    [Fact]
    public async Task The_exceptions_permission_writes_exceptions_and_groups_but_not_the_dictionary()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var a = await admin.CreateProductAsync(setup.ProductRequest("6201"));
        var b = await admin.CreateProductAsync(setup.ProductRequest("6202"));
        var (_, manager) = await factory.SignedInWithAsync(
            admin, "istisna-yoneten", CatalogPermissions.EquivalenceView, CatalogPermissions.EquivalenceExceptionsManage, CatalogPermissions.ProductsView);

        using var exception = await manager.PostAsJsonAsync("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, b.Id, EquivalenceOverrideKind.Equivalent), Ct);
        using var group = await manager.PostAsJsonAsync("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("Grup")), Ct);

        Assert.Equal(HttpStatusCode.Created, exception.StatusCode);
        Assert.Equal(HttpStatusCode.Created, group.StatusCode);
        await AssertForbiddenAsync(manager, "/api/affixes", EquivalenceTestData.Affix("ZZ", setup.Category.Id));
        await AssertForbiddenAsync(manager, "/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(setup.Category.Id, "1#", "2#"));
        using var recompute = await manager.PostAsync("/api/equivalence/recompute", null, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, recompute.StatusCode);
        manager.Dispose();
    }

    private static async Task AssertForbiddenAsync(HttpClient client, string route, object body)
    {
        using var response = await client.PostAsJsonAsync(route, body, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{route}: {response.StatusCode}");
    }
}
