using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class BaseCodeTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<CategorySummary> BearingCategoryAsync(HttpClient admin) =>
        admin.CreateCategoryAsync(attributes: [
            new(null, "İç çap", "mm", AttributeValueType.Number, IncludedInBaseCode: true, IsSearchable: true),
            new(null, "Dış çap", "mm", AttributeValueType.Number, true, true),
            new(null, "Kafes", null, AttributeValueType.Text, false, false),
        ]);

    private static Task<BaseCodeSummary> CreateAsync(HttpClient admin, CategorySummary category, string code, decimal inner, decimal outer, string? cage = null)
    {
        List<AttributeValue> values =
        [
            new(category.Attributes[0].Id, inner, null),
            new(category.Attributes[1].Id, outer, null),
        ];
        if (cage is not null)
        {
            values.Add(new(category.Attributes[2].Id, null, cage));
        }

        return admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(code, category.Id, values));
    }

    [Fact]
    public async Task A_base_code_keeps_its_code_a_canonical_form_its_category_and_its_values()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await BearingCategoryAsync(admin);

        var baseCode = await CreateAsync(admin, category, " 6204-2rs ", 20, 47.5m, "Çelik");
        var fetched = await admin.GetFromJsonAsync<BaseCodeSummary>($"/api/base-codes/{baseCode.Id}", Ct);

        Assert.Equal("6204-2rs", baseCode.Code);
        Assert.Equal("62042RS", baseCode.CanonicalCode);
        Assert.Equal(category.Id, baseCode.CategoryId);
        Assert.Equal(3, fetched!.Values.Count);
        Assert.Equal(47.5m, fetched.Values.Single(v => v.AttributeId == category.Attributes[1].Id).NumberValue);
        Assert.Equal("Çelik", fetched.Values.Single(v => v.AttributeId == category.Attributes[2].Id).TextValue);
    }

    [Fact]
    public async Task A_canonical_code_is_unique_within_a_category_but_not_across_categories()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var first = await BearingCategoryAsync(admin);
        var second = await admin.CreateCategoryAsync();
        await CreateAsync(admin, first, "6004 ZZ", 20, 42);

        using var duplicate = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("6004-zz", first.Id), Ct);
        using var otherCategory = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("6004 ZZ", second.Id), Ct);

        await BranchTests.AssertValidationAsync(duplicate, "code");
        Assert.Equal(HttpStatusCode.Created, otherCategory.StatusCode);
    }

    [Fact]
    public async Task Bad_base_codes_are_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await BearingCategoryAsync(admin);
        var other = await BearingCategoryAsync(admin);
        var inner = category.Attributes[0].Id;

        using var blank = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest(" - ", category.Id), Ct);
        using var noCategory = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("X1", Guid.NewGuid()), Ct);
        using var foreign = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("X2", category.Id, [new(other.Attributes[0].Id, 1, null)]), Ct);
        using var noNumber = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("X3", category.Id, [new(inner, null, "abc")]), Ct);
        using var twice = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("X4", category.Id, [new(inner, 1, null), new(inner, 2, null)]), Ct);
        using var noText = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("X5", category.Id, [new(category.Attributes[2].Id, 5, null)]), Ct);

        await BranchTests.AssertValidationAsync(blank, "code");
        await BranchTests.AssertValidationAsync(noCategory, "categoryId");
        await BranchTests.AssertValidationAsync(foreign, "values");
        await BranchTests.AssertValidationAsync(noNumber, "values");
        await BranchTests.AssertValidationAsync(twice, "values");
        await BranchTests.AssertValidationAsync(noText, "values");
    }

    [Fact]
    public async Task A_base_code_changes_with_its_values_replaced()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await BearingCategoryAsync(admin);
        var baseCode = await CreateAsync(admin, category, "6205", 25, 52, "Çelik");

        using var update = await admin.PutAsJsonAsync($"/api/base-codes/{baseCode.Id}", new SaveBaseCodeRequest(
            "6205 N", category.Id, [new(category.Attributes[0].Id, 26, null), new(category.Attributes[1].Id, 52, null)]), Ct);
        var updated = await update.Content.ReadFromJsonAsync<BaseCodeSummary>(Ct);
        var fetched = await admin.GetFromJsonAsync<BaseCodeSummary>($"/api/base-codes/{baseCode.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("6205N", updated!.CanonicalCode);
        Assert.Equal(2, fetched!.Values.Count);
        Assert.Equal(26m, fetched.Values.Single(v => v.AttributeId == category.Attributes[0].Id).NumberValue);
        Assert.DoesNotContain(fetched.Values, v => v.TextValue is not null);
    }

    [Fact]
    public async Task Base_codes_are_found_by_code_text_and_by_a_numeric_range_of_an_attribute()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await BearingCategoryAsync(admin);
        var small = await CreateAsync(admin, category, "6000", 10, 26);
        var medium = await CreateAsync(admin, category, "6204", 20, 47);
        var large = await CreateAsync(admin, category, "6308", 40, 90);
        var inner = category.Attributes[0].Id;

        var byText = await SearchAsync(admin, $"categoryId={category.Id}&q=62-04");
        var between = await SearchAsync(admin, $"categoryId={category.Id}&attributeId={inner}&min=15&max=25");
        var atLeast = await SearchAsync(admin, $"categoryId={category.Id}&attributeId={inner}&min=20");
        var atMost = await SearchAsync(admin, $"categoryId={category.Id}&attributeId={inner}&max=20");
        var all = await SearchAsync(admin, $"categoryId={category.Id}");
        using var rangeWithoutAttribute = await admin.GetAsync("/api/base-codes?min=5", Ct);

        Assert.Equal([medium.Id], byText.Select(b => b.Id));
        Assert.Equal([medium.Id], between.Select(b => b.Id));
        Assert.Equal([medium.Id, large.Id], atLeast.Select(b => b.Id).Order());
        Assert.Equal([small.Id, medium.Id], atMost.Select(b => b.Id).Order());
        Assert.Equal(3, all.Count);
        await BranchTests.AssertValidationAsync(rangeWithoutAttribute, "attributeId");
    }

    [Fact]
    public async Task An_attribute_that_has_values_cannot_leave_the_template_nor_change_its_type()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await BearingCategoryAsync(admin);
        await CreateAsync(admin, category, "6001", 12, 28);
        var keep = category.Attributes.Skip(1).Select(a => new SaveAttributeRequest(a.Id, a.Name, a.Unit, a.ValueType, a.IncludedInBaseCode, a.IsSearchable)).ToList();
        var inner = category.Attributes[0];

        using var removed = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name, category.CodePrefix, Attributes: keep), Ct);
        using var retyped = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name, category.CodePrefix, Attributes: [
            new(inner.Id, inner.Name, inner.Unit, AttributeValueType.Text, true, true), .. keep]), Ct);

        await BranchTests.AssertValidationAsync(removed, "attributes");
        await BranchTests.AssertValidationAsync(retyped, "attributes");
    }

    [Fact]
    public async Task Base_codes_are_read_with_the_view_permission_and_changed_with_the_manage_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "anakod.gorur", CatalogPermissions.ProductsView);
        using var viewerClient = viewer;

        using var read = await viewer.GetAsync("/api/base-codes", Ct);
        using var write = await viewer.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest("Z1", category.Id), Ct);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    private static async Task<List<BaseCodeSummary>> SearchAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<List<BaseCodeSummary>>($"/api/base-codes?{query}", Ct))!;
}
