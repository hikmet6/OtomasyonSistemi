using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Bearing sizes in <c>GET /api/search</c> (issue 08): <c>d×D×B</c> and <c>d×D</c> in any separator find the cards of the
/// base codes with those sizes (by the size roles) instead of the text, and the size fields list them without text.
/// </summary>
public sealed class SearchSizeTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_size_finds_the_cards_of_the_base_codes_of_that_size_in_every_spelling()
    {
        var (admin, category, _) = await ArrangeAsync();

        foreach (var query in new[] { "20x47x14", "20X47", "20*47*14", "20×47×14", "20 x 47" })
        {
            var answer = await SearchAsync(admin, $"q={Uri.EscapeDataString(query)}&categoryId={category}");

            Assert.Equal(SearchKind.Size, answer.Kind);
            Assert.Empty(answer.Notices);
            var group = Assert.Single(answer.Groups);
            Assert.Equal(["SZ-6204", "SZ-6204 2RS"], group.Layers.Single().Cards.Select(c => c.Designation));
            Assert.Equal(SearchLayer.Dimension, group.Layers.Single().Layer);
        }

        var other = await SearchAsync(admin, $"q=30x62&categoryId={category}");
        Assert.Equal(["SZ-6206"], other.Groups.Single().Layers.Single().Cards.Select(c => c.Designation));
    }

    [Fact]
    public async Task The_size_fields_list_cards_without_text_and_a_size_nobody_has_falls_back_to_text()
    {
        var (admin, category, _) = await ArrangeAsync();

        var bore = await SearchAsync(admin, $"bore=20&categoryId={category}");
        var width = await SearchAsync(admin, $"bore=30&outer=62&width=16&categoryId={category}");
        var none = await SearchAsync(admin, $"q=99x199&categoryId={category}");

        Assert.Equal(SearchKind.Filter, bore.Kind);
        Assert.Equal(["SZ-6204", "SZ-6204 2RS"], bore.Groups.Single().Layers.Single().Cards.Select(c => c.Designation));
        Assert.Equal(["SZ-6206"], width.Groups.Single().Layers.Single().Cards.Select(c => c.Designation));
        Assert.NotEqual(SearchKind.Size, none.Kind);
        Assert.Empty(none.Notices);
        Assert.Equal(["SZ-ÇUBUK 99x199"], none.Groups.SelectMany(g => g.Layers).SelectMany(l => l.Cards).Select(c => c.Designation));
    }

    private async Task<(HttpClient Admin, Guid Category, List<ProductSummary> Cards)> ArrangeAsync()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(attributes:
        [
            new(null, "İç çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Bore),
            new(null, "Dış çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Outer),
            new(null, "Genişlik", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Width),
        ]);
        var (d, dd, b) = (category.Attributes[0].Id, category.Attributes[1].Id, category.Attributes[2].Id);
        var small = await admin.PostAsync<BaseCodeSummary>(
            "/api/base-codes", new SaveBaseCodeRequest("SZ6204", category.Id, [new(d, 20, null), new(dd, 47, null), new(b, 14, null)]));
        var large = await admin.PostAsync<BaseCodeSummary>(
            "/api/base-codes", new SaveBaseCodeRequest("SZ6206", category.Id, [new(d, 30, null), new(dd, 62, null), new(b, 16, null)]));
        var brand = await admin.CreateBrandAsync();
        var unit = await admin.CreateUnitAsync();
        List<ProductSummary> cards =
        [
            await admin.CreateProductAsync(new SaveProductRequest(category.Id, small.Id, brand.Id, "SZ-6204 2RS", null, unit.Id)),
            await admin.CreateProductAsync(new SaveProductRequest(category.Id, small.Id, brand.Id, "SZ-6204", null, unit.Id)),
            await admin.CreateProductAsync(new SaveProductRequest(category.Id, large.Id, brand.Id, "SZ-6206", null, unit.Id)),
            await admin.CreateProductAsync(new SaveProductRequest(category.Id, null, brand.Id, "SZ-ÇUBUK 99x199", null, unit.Id)),
        ];
        return (admin, category.Id, cards);
    }

    private static async Task<SearchResponse> SearchAsync(HttpClient admin, string query) =>
        (await admin.GetFromJsonAsync<SearchResponse>($"/api/search?{query}", Ct))!;
}
