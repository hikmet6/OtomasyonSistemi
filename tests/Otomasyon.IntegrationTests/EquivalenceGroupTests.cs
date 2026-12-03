using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Eşdeğer Grupları: cards of a category kept by hand are made equivalent by membership.</summary>
public sealed class EquivalenceGroupTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Members_of_a_group_are_each_others_equivalents_and_only_cards_kept_by_hand_may_join()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var grease = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = grease };
        var automatic = await admin.CreateSetupAsync();
        var lgmt = await admin.CreateProductAsync(setup.ProductRequest("LGMT 2/1"));
        var alvania = await admin.CreateProductAsync(setup.ProductRequest("ALVANIA EP2"));
        var bearing = await admin.CreateProductAsync(automatic.ProductRequest("6204"));

        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest("Lityum EP2 gres"));
        using var members = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}/members", new SetEquivalenceGroupMembersRequest([lgmt.Id, alvania.Id]), Ct);
        using var refused = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}/members", new SetEquivalenceGroupMembersRequest([lgmt.Id, bearing.Id]), Ct);
        using var duplicate = await admin.PostAsJsonAsync("/api/equivalence/groups", new SaveEquivalenceGroupRequest("lityum ep2 GRES"), Ct);
        var equivalents = await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{lgmt.Id}/equivalents", Ct);
        var listed = Assert.Single((await admin.GetFromJsonAsync<List<EquivalenceGroupSummary>>("/api/equivalence/groups?q=lityum", Ct))!);

        Assert.Equal(HttpStatusCode.OK, members.StatusCode);
        await BranchTests.AssertValidationAsync(refused, "productIds");
        await BranchTests.AssertValidationAsync(duplicate, "name");
        Assert.Equal(ParseStatus.Manual, lgmt.ParseStatus);
        var row = Assert.Single(equivalents!.Group);
        Assert.Equal((alvania.Id, "Grup: Lityum EP2 gres"), (row.Id, row.Reason));
        Assert.Equal(2, listed.MemberCount);
    }

    [Fact]
    public async Task Replacing_the_members_drops_the_others_and_a_card_in_another_group_must_leave_it_first()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var oil = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Yağ"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = oil };
        var a = await admin.CreateProductAsync(setup.ProductRequest("ISO VG 68 A"));
        var b = await admin.CreateProductAsync(setup.ProductRequest("ISO VG 68 B"));
        var first = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("VG68")));
        var second = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("VG68")));

        using var both = await admin.PutAsJsonAsync($"/api/equivalence/groups/{first.Id}/members", new SetEquivalenceGroupMembersRequest([a.Id, b.Id]), Ct);
        using var taken = await admin.PutAsJsonAsync($"/api/equivalence/groups/{second.Id}/members", new SetEquivalenceGroupMembersRequest([a.Id]), Ct);
        using var onlyB = await admin.PutAsJsonAsync($"/api/equivalence/groups/{first.Id}/members", new SetEquivalenceGroupMembersRequest([b.Id]), Ct);
        var members = await admin.GetFromJsonAsync<List<EquivalentProduct>>($"/api/equivalence/groups/{first.Id}/members", Ct);
        using var deleted = await admin.DeleteAsync($"/api/equivalence/groups/{first.Id}", Ct);
        var afterDelete = await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{b.Id}/equivalents", Ct);

        await BranchTests.AssertValidationAsync(taken, "productIds");
        Assert.Equal(HttpStatusCode.OK, onlyB.StatusCode);
        Assert.Equal([b.Id], members!.Select(m => m.Id));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(afterDelete!.Group);
    }

    [Fact]
    public async Task A_stale_group_edit_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("Grup")));

        using var first = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}", new SaveEquivalenceGroupRequest(group.Name, "not", group.RowVersion), Ct);
        using var stale = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}", new SaveEquivalenceGroupRequest(group.Name, "başka", group.RowVersion), Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }
}
