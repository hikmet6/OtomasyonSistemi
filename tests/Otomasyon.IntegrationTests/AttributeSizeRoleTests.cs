using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The size role of a number attribute (Ölçü rolü, issue 08): which of a bearing's d, D and B it holds, so the search can
/// compare base codes by size. One attribute per role in a category, numbers only; a request without the field clears it.
/// </summary>
public sealed class AttributeSizeRoleTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SaveAttributeRequest Number(string name, AttributeSizeRole role) =>
        new(null, name, "mm", AttributeValueType.Number, IncludedInBaseCode: true, IsSearchable: true, role);

    [Fact]
    public async Task Size_roles_are_saved_and_listed()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var category = await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(
            CatalogTestData.NewName("Rulman"),
            CatalogTestData.NewPrefix(),
            Attributes: [Number("İç çap", AttributeSizeRole.Bore), Number("Dış çap", AttributeSizeRole.Outer), Number("Genişlik", AttributeSizeRole.Width), Number("Ağırlık", AttributeSizeRole.None)]));
        var listed = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Single(c => c.Id == category.Id);

        Assert.Equal(
            [AttributeSizeRole.Bore, AttributeSizeRole.Outer, AttributeSizeRole.Width, AttributeSizeRole.None],
            listed.Attributes.Select(a => a.SizeRole));
    }

    [Fact]
    public async Task A_role_given_twice_in_a_category_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest(
            CatalogTestData.NewName("Rulman"),
            CatalogTestData.NewPrefix(),
            Attributes: [Number("İç çap", AttributeSizeRole.Bore), Number("Delik", AttributeSizeRole.Bore)]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("birden çok özelliğe", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_text_attribute_cannot_hold_a_size()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest(
            CatalogTestData.NewName("Rulman"),
            CatalogTestData.NewPrefix(),
            Attributes: [new SaveAttributeRequest(null, "Kafes", null, AttributeValueType.Text, false, false, AttributeSizeRole.Width)]), Ct);
        using var unknown = await admin.PostAsJsonAsync("/api/categories", new SaveCategoryRequest(
            CatalogTestData.NewName("Rulman"),
            CatalogTestData.NewPrefix(),
            Attributes: [Number("İç çap", (AttributeSizeRole)9)]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("sayı tipinde değil", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task A_request_written_before_the_field_still_saves_and_clears_the_role()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(
            CatalogTestData.NewName("Rulman"), CatalogTestData.NewPrefix(), Attributes: [Number("İç çap", AttributeSizeRole.Bore)]));
        var attribute = category.Attributes.Single();

        // The JSON an older client sends: no sizeRole in the attribute row.
        using var response = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", new
        {
            name = category.Name,
            codePrefix = category.CodePrefix,
            attributes = new[] { new { id = attribute.Id, name = attribute.Name, unit = attribute.Unit, valueType = attribute.ValueType, includedInBaseCode = true, isSearchable = true } },
        }, Ct);
        var listed = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Single(c => c.Id == category.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AttributeSizeRole.None, listed.Attributes.Single().SizeRole);
    }
}
