using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Loading the default dictionary: by hand, with the owner's category mapping, idempotent.</summary>
public sealed class LoadDefaultsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] SubcategoryNames =
        ["Sabit Bilyalı", "Eğik Bilyalı", "Oynak Bilyalı", "Silindirik Makaralı", "Konik Makaralı", "Oynak Makaralı", "İğneli", "Eksenel", "Yataklı Rulman"];

    [Fact]
    public async Task A_mapped_group_opens_its_subcategories_and_loads_once_and_a_missing_brand_waits_for_the_next_run()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var brand in new[] { "SKF", "FAG", "NSK", "NTN", "Koyo", "Nachi" })
        {
            await admin.BrandAsync(brand);
        }

        var bearing = await admin.CreateCategoryAsync();
        var linear = await admin.CreateCategoryAsync();
        var belt = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var mapping = new Dictionary<string, Guid> { ["Rulman"] = bearing.Id, ["Lineer"] = linear.Id, ["Kayis"] = belt.Id };

        var first = await admin.LoadDefaultsAsync(new(mapping));
        var again = await admin.LoadDefaultsAsync(new(mapping));
        await admin.BrandAsync("PRS");
        var afterBrand = await admin.LoadDefaultsAsync(new(mapping));

        Assert.Equal(SubcategoryNames.Length, first.CategoriesAdded);
        Assert.True(first.AffixesAdded > 150, $"{first.AffixesAdded} ek eklendi");
        Assert.Equal(4, first.BaseRulesAdded);
        Assert.Equal(3, first.BaseAliasesAdded);
        Assert.Contains(first.Skipped, s => s.Group == "RulmanAksesuar");
        Assert.Contains(first.Skipped, s => s.Item == "S (INA)");
        Assert.Contains(first.Skipped, s => s.Item == "3 (PRS)");
        Assert.Equal((0, 0, 0, 0, 0), (again.CategoriesAdded, again.AffixesAdded, again.ClassRelationsAdded, again.BaseRulesAdded, again.BaseAliasesAdded));
        Assert.Equal(2, afterBrand.AffixesAdded);

        var categories = await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct);
        Assert.Equal(SubcategoryNames.Order(), categories!.Where(c => c.ParentId == bearing.Id).Select(c => c.Name).Order());
        var affixes = await admin.GetFromJsonAsync<List<AffixDefinitionSummary>>($"/api/affixes?categoryId={bearing.Id}&q=VV", Ct);
        Assert.Equal("NSK", Assert.Single(affixes!, a => a.Token == "VV").BrandName);
    }

    /// <summary>Pairs are never followed twice, so a chained one would find nothing and the screen would refuse to save it again.</summary>
    [Theory]
    [InlineData("X3206", "3206", "3206 → 5206")]
    [InlineData("5206", "X5206", "3206 → 5206")]
    [InlineData("YAR205", "X205", "UC205 → YAR205")]
    public async Task A_default_pair_that_would_chain_with_a_pair_of_the_owner_is_skipped_and_said_so(string from, string to, string item)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearing = await admin.CreateCategoryAsync();
        var own = await admin.PostAsync<BaseCodeAliasSummary>("/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(bearing.Id, from, to, BaseCodeAliasKind.Full));

        var loaded = await admin.LoadDefaultsAsync(new(new Dictionary<string, Guid> { ["Rulman"] = bearing.Id }));
        var aliases = (await admin.GetFromJsonAsync<List<BaseCodeAliasSummary>>($"/api/equivalence/base-aliases?categoryId={bearing.Id}", Ct))!;
        using var edited = await admin.PutAsJsonAsync(
            $"/api/equivalence/base-aliases/{own.Id}", new SaveBaseCodeAliasRequest(bearing.Id, from, to, BaseCodeAliasKind.Full, "Not", own.RowVersion), Ct);

        Assert.Equal((2, 3), (loaded.BaseAliasesAdded, aliases.Count));
        Assert.DoesNotContain(aliases, a => $"{a.FromCode} → {a.ToCode}" == item);
        Assert.Equal(("Rulman", $"Eşler zincirlenemez: bu kategoride zaten {from} → {to} var."),
            Assert.Single(loaded.Skipped, s => s.Item == item).Then(s => (s.Group, s.Reason)));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
    }

    [Fact]
    public async Task Without_a_mapping_every_group_is_skipped_unless_the_roots_are_opened()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var skipped = await admin.LoadDefaultsAsync(new(null));
        var opened = await admin.LoadDefaultsAsync(new(null, CreateMissingRoots: true));
        var reopened = await admin.LoadDefaultsAsync(new(null, CreateMissingRoots: true));

        Assert.Equal(["Kayis", "Lineer", "Rulman", "RulmanAksesuar"], skipped.Skipped.Select(s => s.Group).Distinct().Order());
        Assert.Equal(0, skipped.AffixesAdded);
        Assert.Equal(4 + SubcategoryNames.Length, opened.CategoriesAdded);
        Assert.Equal((0, 0), (reopened.CategoriesAdded, reopened.AffixesAdded));
        var categories = await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct);
        Assert.Contains(categories!, c => c is { Name: "Kayış", CodeScheme: CodeScheme.Belt, ParentId: null });
        Assert.Contains(categories!, c => c is { Name: "Rulman Aksesuarları", ParentId: null });
    }

    [Fact]
    public async Task An_unknown_group_or_category_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var group = await admin.PostAsJsonAsync("/api/equivalence/load-defaults", new LoadEquivalenceDefaultsRequest(new Dictionary<string, Guid> { ["Gres"] = Guid.NewGuid() }), Ct);
        using var category = await admin.PostAsJsonAsync("/api/equivalence/load-defaults", new LoadEquivalenceDefaultsRequest(new Dictionary<string, Guid> { ["Rulman"] = Guid.NewGuid() }), Ct);

        await BranchTests.AssertValidationAsync(group, "categories");
        await BranchTests.AssertValidationAsync(category, "categories.Rulman");
    }

    [Fact]
    public async Task The_groups_are_listed_for_the_mapping_screen_and_loading_needs_the_manage_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "varsayilan-goren", CatalogPermissions.EquivalenceView);

        var groups = await viewer.GetFromJsonAsync<List<EquivalenceDefaultGroup>>("/api/equivalence/default-groups", Ct);
        using var load = await viewer.PostAsJsonAsync("/api/equivalence/load-defaults", new LoadEquivalenceDefaultsRequest(null), Ct);

        Assert.Equal(["Rulman", "RulmanAksesuar", "Lineer", "Kayis"], groups!.Select(g => g.Key));
        Assert.Equal(SubcategoryNames, groups![0].Subcategories);
        Assert.Equal(HttpStatusCode.Forbidden, load.StatusCode);
        viewer.Dispose();
    }

    /// <summary>
    /// Review 07 I5: opening categories needs Definitions.Manage as on the Kategoriler screen, so a dictionary manager
    /// without it may only load into categories that already exist.
    /// </summary>
    [Fact]
    public async Task Loading_that_opens_categories_needs_the_definitions_permission_too()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, manager) = await factory.SignedInWithAsync(
            admin, "sozluk-yoneten", CatalogPermissions.EquivalenceView, CatalogPermissions.EquivalenceManage);
        var lineer = await admin.CreateCategoryAsync();
        var rulman = await admin.CreateCategoryAsync();
        var before = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Count;

        using var opening = await manager.PostAsJsonAsync(
            "/api/equivalence/load-defaults", new LoadEquivalenceDefaultsRequest(new Dictionary<string, Guid> { ["Rulman"] = rulman.Id }), Ct);
        var problem = await opening.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(Ct);
        var after = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Count;
        using var existing = await manager.PostAsJsonAsync(
            "/api/equivalence/load-defaults", new LoadEquivalenceDefaultsRequest(new Dictionary<string, Guid> { ["Lineer"] = lineer.Id }), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, opening.StatusCode);
        Assert.Contains("kategori", problem!.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, after);
        Assert.Equal(HttpStatusCode.OK, existing.StatusCode);
        manager.Dispose();
    }
}
