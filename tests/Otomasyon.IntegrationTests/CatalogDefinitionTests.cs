using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Units, brands and categories with their attribute templates.</summary>
public sealed class CatalogDefinitionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_unit_is_created_changed_and_listed_by_name()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var name = CatalogTestData.NewName("Metre");

        var unit = await admin.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest($"  {name}  ", " m "));
        using var update = await admin.PutAsJsonAsync($"/api/units/{unit.Id}", new SaveUnitRequest(name, "mt"), Ct);
        var list = await admin.GetFromJsonAsync<List<UnitSummary>>("/api/units", Ct);

        Assert.Equal(name, unit.Name);
        Assert.Equal("m", unit.Symbol);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Contains(list!, u => u.Id == unit.Id && u.Symbol == "mt");
    }

    [Fact]
    public async Task A_unit_needs_a_name_and_a_symbol_and_the_name_is_unique_ignoring_case()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var existing = await admin.CreateUnitAsync();

        using var noName = await admin.PostAsJsonAsync("/api/units", new SaveUnitRequest("  ", "x"), Ct);
        using var noSymbol = await admin.PostAsJsonAsync("/api/units", new SaveUnitRequest("Yeni", ""), Ct);
        using var duplicate = await admin.PostAsJsonAsync("/api/units", new SaveUnitRequest(existing.Name.ToUpperInvariant(), "x"), Ct);
        using var unknown = await admin.PutAsJsonAsync($"/api/units/{Guid.NewGuid()}", new SaveUnitRequest("Yok", "y"), Ct);

        await BranchTests.AssertValidationAsync(noName, "name");
        await BranchTests.AssertValidationAsync(noSymbol, "symbol");
        await BranchTests.AssertValidationAsync(duplicate, "name");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task A_brand_is_created_and_made_passive_and_its_name_is_unique()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var brand = await admin.CreateBrandAsync();

        using var passive = await admin.PutAsJsonAsync($"/api/brands/{brand.Id}", new SaveBrandRequest(brand.Name, IsActive: false), Ct);
        var updated = await passive.Content.ReadFromJsonAsync<BrandSummary>(Ct);
        using var duplicate = await admin.PostAsJsonAsync("/api/brands", new SaveBrandRequest(brand.Name), Ct);
        using var blank = await admin.PostAsJsonAsync("/api/brands", new SaveBrandRequest(" "), Ct);

        Assert.True(brand.IsActive);
        Assert.False(updated!.IsActive);
        await BranchTests.AssertValidationAsync(duplicate, "name");
        await BranchTests.AssertValidationAsync(blank, "name");
    }

    [Fact]
    public async Task A_category_keeps_its_prefix_in_upper_case_with_defaults_and_its_attribute_template_in_order()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var prefix = CatalogTestData.NewPrefix();

        var category = await admin.CreateCategoryAsync(prefix.ToLowerInvariant(), [
            new(null, "İç çap", "mm", AttributeValueType.Number, IncludedInBaseCode: true, IsSearchable: true),
            new(null, "Dış çap", "mm", AttributeValueType.Number, true, true),
            new(null, "Kafes", null, AttributeValueType.Text, false, false),
        ]);

        Assert.Equal(prefix, category.CodePrefix);
        Assert.Equal(3, category.TargetMonths);
        Assert.Equal(EquivalenceMode.Automatic, category.EquivalenceMode);
        Assert.False(category.TracksStorageCondition);
        Assert.Equal(["İç çap", "Dış çap", "Kafes"], category.Attributes.Select(a => a.Name));
        Assert.Equal([true, true, false], category.Attributes.Select(a => a.IncludedInBaseCode));
        Assert.Equal([true, true, false], category.Attributes.Select(a => a.IsSearchable));
        Assert.Equal(AttributeValueType.Text, category.Attributes[2].ValueType);
    }

    [Fact]
    public async Task A_category_stores_its_settings_and_sits_under_a_parent()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var parent = await admin.CreateCategoryAsync();

        var child = await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(
            CatalogTestData.NewName("Alt"), CatalogTestData.NewPrefix(), parent.Id, TracksStorageCondition: true, TargetMonths: 6, EquivalenceMode: EquivalenceMode.Manual));
        var list = await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct);

        Assert.Equal(parent.Id, child.ParentId);
        Assert.True(child.TracksStorageCondition);
        Assert.Equal(6, child.TargetMonths);
        Assert.Equal(EquivalenceMode.Manual, child.EquivalenceMode);
        Assert.Contains(list!, c => c.Id == child.Id && c.ParentId == parent.Id);
    }

    [Theory]
    [InlineData("A", "codePrefix")]
    [InlineData("ABCDEFG", "codePrefix")]
    [InlineData("1AB", "codePrefix")]
    [InlineData("AB-C", "codePrefix")]
    [InlineData("  ", "codePrefix")]
    public async Task A_bad_category_prefix_is_refused(string prefix, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Kategori"), prefix), Ct);

        await BranchTests.AssertValidationAsync(response, field);
    }

    [Fact]
    public async Task Other_category_fields_are_checked()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var noName = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest(" ", CatalogTestData.NewPrefix()), Ct);
        using var months = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest("Ay", CatalogTestData.NewPrefix(), TargetMonths: 0), Ct);
        using var mode = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest("Mod", CatalogTestData.NewPrefix(), EquivalenceMode: (EquivalenceMode)9), Ct);
        using var parent = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest("Ebeveyn", CatalogTestData.NewPrefix(), Guid.NewGuid()), Ct);
        using var twice = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest("Çift", CatalogTestData.NewPrefix(), Attributes: [
            new(null, "Ölçü", null, AttributeValueType.Number, false, false), new(null, "ÖLÇÜ", null, AttributeValueType.Text, false, false)]), Ct);

        await BranchTests.AssertValidationAsync(noName, "name");
        await BranchTests.AssertValidationAsync(months, "targetMonths");
        await BranchTests.AssertValidationAsync(mode, "equivalenceMode");
        await BranchTests.AssertValidationAsync(parent, "parentId");
        await BranchTests.AssertValidationAsync(twice, "attributes");
    }

    [Fact]
    public async Task Two_categories_cannot_share_a_prefix()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var first = await admin.CreateCategoryAsync();

        using var duplicate = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest("Aynı önek", first.CodePrefix.ToLowerInvariant()), Ct);

        await BranchTests.AssertValidationAsync(duplicate, "codePrefix");
    }

    [Fact]
    public async Task A_category_cannot_move_under_itself_or_its_own_descendant()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var top = await admin.CreateCategoryAsync();
        var middle = await admin.CreateCategoryAsync(parentId: top.Id);
        var bottom = await admin.CreateCategoryAsync(parentId: middle.Id);

        using var underSelf = await admin.PutAsJsonAsync($"/api/categories/{top.Id}", new SaveCategoryRequest(top.Name, top.CodePrefix, top.Id), Ct);
        using var underBottom = await admin.PutAsJsonAsync($"/api/categories/{top.Id}", new SaveCategoryRequest(top.Name, top.CodePrefix, bottom.Id), Ct);
        using var fine = await admin.PutAsJsonAsync($"/api/categories/{bottom.Id}", new SaveCategoryRequest(bottom.Name, bottom.CodePrefix, top.Id), Ct);

        await BranchTests.AssertValidationAsync(underSelf, "parentId");
        await BranchTests.AssertValidationAsync(underBottom, "parentId");
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [Fact]
    public async Task Saving_a_category_replaces_its_template_keeping_the_ids_of_attributes_that_stay()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(attributes: [
            new(null, "iç", "mm", AttributeValueType.Number, true, true),
            new(null, "dış", "mm", AttributeValueType.Number, true, true),
        ]);
        var inner = category.Attributes[0];

        using var update = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name, category.CodePrefix, Attributes: [
            new(null, "B", "mm", AttributeValueType.Number, false, true),
            new(inner.Id, "İç çap", "mm", AttributeValueType.Number, true, false),
        ]), Ct);
        var updated = await update.Content.ReadFromJsonAsync<CategorySummary>(Ct);
        var fetched = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Single(c => c.Id == category.Id);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(["B", "İç çap"], updated!.Attributes.Select(a => a.Name));
        Assert.Equal(inner.Id, updated.Attributes[1].Id);
        Assert.False(updated.Attributes[1].IsSearchable);
        Assert.Equal(["B", "İç çap"], fetched.Attributes.Select(a => a.Name));
    }

    [Fact]
    public async Task An_attribute_of_another_category_cannot_be_named_in_a_template()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var other = await admin.CreateCategoryAsync(attributes: [new(null, "x", null, AttributeValueType.Text, false, false)]);
        var category = await admin.CreateCategoryAsync();

        using var response = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", new SaveCategoryRequest(
            category.Name, category.CodePrefix, Attributes: [new(other.Attributes[0].Id, "x", null, AttributeValueType.Text, false, false)]), Ct);

        await BranchTests.AssertValidationAsync(response, "attributes");
    }

    [Fact]
    public async Task Definitions_are_read_with_the_view_permission_and_changed_with_the_definitions_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "katalog.gorur", CatalogPermissions.ProductsView);
        var (_, definer) = await factory.SignedInWithAsync(admin, "katalog.tanimlayan", CatalogPermissions.ProductsView, CatalogPermissions.DefinitionsManage);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "katalog.hicbir");
        using var viewerClient = viewer;
        using var definerClient = definer;
        using var nobodyClient = nobody;

        using var viewerUnits = await viewer.GetAsync("/api/units", Ct);
        using var viewerBrand = await viewer.PostAsJsonAsync("/api/brands", new SaveBrandRequest(CatalogTestData.NewName("Marka")), Ct);
        using var viewerCategory = await viewer.PostAsJsonAsync("/api/categories", new SaveCategoryRequest("K", "KK"), Ct);
        using var definerBrand = await definer.PostAsJsonAsync("/api/brands", new SaveBrandRequest(CatalogTestData.NewName("Marka")), Ct);
        using var nobodyCategories = await nobody.GetAsync("/api/categories", Ct);

        Assert.Equal(HttpStatusCode.OK, viewerUnits.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerBrand.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerCategory.StatusCode);
        Assert.Equal(HttpStatusCode.Created, definerBrand.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nobodyCategories.StatusCode);
    }

    [Theory]
    [InlineData("units", "name")]
    [InlineData("brands", "name")]
    [InlineData("categories", "codePrefix")]
    [InlineData("base-codes", "code")]
    public async Task Simultaneous_creations_of_the_same_definition_give_one_created_and_validation_errors(string path, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        object body = path switch
        {
            "units" => new SaveUnitRequest(CatalogTestData.NewName("Yarış Birim"), "yb"),
            "brands" => new SaveBrandRequest(CatalogTestData.NewName("Yarış Marka")),
            "categories" => new SaveCategoryRequest("Yarış Kategori", CatalogTestData.NewPrefix()),
            _ => new SaveBaseCodeRequest("YARIS-6204", (await admin.CreateCategoryAsync()).Id),
        };

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => admin.PostAsJsonAsync($"/api/{path}", body, Ct)));
        var refused = responses.Where(r => r.StatusCode == HttpStatusCode.BadRequest).ToList();
        var statuses = responses.Select(r => r.StatusCode).ToList();

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.DoesNotContain(HttpStatusCode.InternalServerError, statuses);
        Assert.Equal(7, refused.Count);
        foreach (var response in refused)
        {
            await BranchTests.AssertValidationAsync(response, field);
        }

        foreach (var response in responses)
        {
            response.Dispose();
        }
    }
}
