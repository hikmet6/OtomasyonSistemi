using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using static Otomasyon.IntegrationTests.EquivalenceTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The affix dictionary (Ek Kod Sözlüğü) through the API.</summary>
public sealed class AffixDefinitionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_entry_is_saved_normalized_and_raises_the_equivalence_version()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var before = await factory.VersionAsync();

        var affix = await admin.CreateAffixAsync(Affix("2znr", category.Id, "segman", "kapak-2", "SEGMAN"));
        var pattern = await admin.CreateAffixAsync(Affix("g#", category.Id));

        Assert.Equal("2ZNR", affix.Token);
        Assert.Equal(["KAPAK-2", "SEGMAN"], affix.Classes);
        Assert.Equal(AffixSource.Manual, affix.Source);
        Assert.Equal("G#", pattern.Token);
        Assert.Equal(before + 2, await factory.VersionAsync());
    }

    [Fact]
    public async Task A_token_is_unique_per_category_position_and_brand()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var brand = await admin.CreateBrandAsync();
        await admin.CreateAffixAsync(Affix("XQ", category.Id, "A"));

        using var duplicate = await admin.PostAsJsonAsync("/api/affixes", Affix("xq", category.Id, "B"), Ct);
        await admin.CreateAffixAsync(Affix("XQ", category.Id, "A") with { Position = AffixPosition.Prefix });
        await admin.CreateAffixAsync(Affix("XQ", category.Id, "A") with { BrandId = brand.Id });
        using var brandDuplicate = await admin.PostAsJsonAsync("/api/affixes", Affix("XQ", category.Id, "C") with { BrandId = brand.Id }, Ct);

        await BranchTests.AssertValidationAsync(duplicate, "token");
        await BranchTests.AssertValidationAsync(brandDuplicate, "token");
    }

    private static (string Field, SaveAffixDefinitionRequest Request)[] BrokenRules(Guid category) =>
    [
        ("brandId", Affix("3", category, "KAPLAMA")),
        ("classes", new("ZZ", AffixPosition.Suffix, category, null, [], AffixEffect.Determining)),
        ("effect", new("NU", AffixPosition.Series, category, null, ["SERI"], AffixEffect.Determining)),
        ("effect", new("NU", AffixPosition.Series, category, null, ["SERI"], AffixEffect.Neutral)),
        ("token", Affix("Z#Z", category)),
        ("token", Affix("#", category)),
        ("token", Affix("ÇOK", category)),
        ("classes", Affix("ZZ", category, "KAPAK 2")),
        ("categoryId", Affix("ZZ", Guid.NewGuid())),
    ];

    [Fact]
    public async Task An_entry_that_breaks_a_rule_is_refused_with_its_field()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();

        foreach (var (field, request) in BrokenRules(category.Id))
        {
            using var response = await admin.PostAsJsonAsync("/api/affixes", request, Ct);
            await BranchTests.AssertValidationAsync(response, field);
        }
    }

    [Fact]
    public async Task A_change_on_an_old_copy_is_refused_and_a_current_one_is_saved()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var affix = await admin.CreateAffixAsync(Affix("W33", category.Id));

        using var first = await admin.PutAsJsonAsync(
            $"/api/affixes/{affix.Id}", Affix("W33", category.Id, "W33") with { RowVersion = affix.RowVersion }, Ct);
        using var stale = await admin.PutAsJsonAsync($"/api/affixes/{affix.Id}", Affix("W33", category.Id) with { RowVersion = affix.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(AffixEffect.Determining, (await first.Content.ReadFromJsonAsync<AffixDefinitionSummary>(Ct))!.Effect);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task A_deleted_entry_leaves_the_list()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var affix = await admin.CreateAffixAsync(Affix("DEL1", category.Id));

        using var delete = await admin.DeleteAsync($"/api/affixes/{affix.Id}", Ct);
        var list = await admin.GetFromJsonAsync<List<AffixDefinitionSummary>>($"/api/affixes?categoryId={category.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.DoesNotContain(list!, a => a.Id == affix.Id);
    }

    [Fact]
    public async Task The_list_of_a_category_shows_what_counts_for_it_and_what_its_subcategories_add()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var root = await admin.CreateCategoryAsync();
        var child = await admin.CreateCategoryAsync(parentId: root.Id);
        var other = await admin.CreateCategoryAsync();
        var general = await admin.CreateAffixAsync(Affix("LST1", root.Id));
        var deep = await admin.CreateAffixAsync(Affix("LST2", child.Id, "B40"));
        var elsewhere = await admin.CreateAffixAsync(Affix("LST3", other.Id));
        var lookAlike = await admin.CreateAffixAsync(Affix("LST4", child.Id, "XB40"));

        var ofChild = await admin.GetFromJsonAsync<List<AffixDefinitionSummary>>($"/api/affixes?categoryId={child.Id}", Ct);
        var ofRoot = await admin.GetFromJsonAsync<List<AffixDefinitionSummary>>($"/api/affixes?categoryId={root.Id}", Ct);
        var byClass = await admin.GetFromJsonAsync<List<AffixDefinitionSummary>>($"/api/affixes?classCode=b40&categoryId={root.Id}", Ct);
        var byToken = await admin.GetFromJsonAsync<List<AffixDefinitionSummary>>("/api/affixes?q=lst3", Ct);

        Assert.Equal(new[] { general.Id, deep.Id, lookAlike.Id }.Order(), ofChild!.Select(a => a.Id).Order());
        Assert.Equal(new[] { general.Id, deep.Id, lookAlike.Id }.Order(), ofRoot!.Select(a => a.Id).Order());
        Assert.Equal(deep.Id, Assert.Single(byClass!).Id);
        Assert.Equal(elsewhere.Id, Assert.Single(byToken!).Id);
        Assert.Equal(child.Name, ofChild!.Single(a => a.Id == deep.Id).CategoryName);
    }

    [Fact]
    public async Task Viewing_and_managing_the_dictionary_need_their_permissions()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "sozluk-goren", CatalogPermissions.EquivalenceView);
        var (_, manager) = await factory.SignedInWithAsync(admin, "sozluk-yoneten", CatalogPermissions.EquivalenceView, CatalogPermissions.EquivalenceManage);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "sozluk-yok", CatalogPermissions.ProductsView);

        using var nobodyList = await nobody.GetAsync("/api/affixes", Ct);
        using var viewerList = await viewer.GetAsync("/api/affixes", Ct);
        using var viewerCreate = await viewer.PostAsJsonAsync("/api/affixes", Affix("PERM1", category.Id), Ct);
        using var managerCreate = await manager.PostAsJsonAsync("/api/affixes", Affix("PERM1", category.Id), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, nobodyList.StatusCode);
        Assert.Equal(HttpStatusCode.OK, viewerList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerCreate.StatusCode);
        Assert.Equal(HttpStatusCode.Created, managerCreate.StatusCode);
        viewer.Dispose();
        manager.Dispose();
        nobody.Dispose();
    }
}
