using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// V belt codes in <c>GET /api/search</c> (issue 08): every spelling of a belt finds its cards in the first layer; a code
/// without a length type reads in each type as labelled groups; a top width × length finds the belts of that size.
/// </summary>
public sealed class SearchBeltTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_spelling_of_a_belt_finds_its_cards()
    {
        var (admin, category, setup) = await ArrangeAsync();
        await admin.CreateProductAsync(setup.ProductRequest("SPC 5300 Lw") with { CategoryId = category.Id });

        foreach (var query in new[] { "SPC 5300 Lw", "SPC5300", "spc 5244 li", "SPC 5300 Ld" })
        {
            var answer = await SearchAsync(admin, category, query);

            Assert.Equal(SearchKind.Belt, answer.Kind);
            var exact = answer.Groups.Where(g => g.Reading is not null).SelectMany(g => g.Layers).Where(l => l.Layer == SearchLayer.Exact).SelectMany(l => l.Cards);
            Assert.Contains(exact, c => c.Designation == "SPC 5300 Lw");
        }
    }

    [Fact]
    public async Task A_belt_without_a_length_type_reads_in_each_type_and_a_size_finds_the_belts()
    {
        var (admin, category, setup) = await ArrangeAsync();
        await admin.CreateProductAsync(setup.ProductRequest("B 1350 Li") with { CategoryId = category.Id });
        await admin.CreateProductAsync(setup.ProductRequest("B 1310 Li") with { CategoryId = category.Id });

        var answer = await SearchAsync(admin, category, "B 1350");
        var written = await SearchAsync(admin, category, "B 1350 Li");
        var size = await SearchAsync(admin, category, "17x1350");

        Assert.Equal(["Li 1350", "Lw 1350", "La 1350"], answer.Groups.Where(g => g.Reading is not null).Select(g => g.Reading!.Label));
        Assert.Equal(["B 1350 Li"], answer.Groups[0].Layers.Single(l => l.Layer == SearchLayer.Exact).Cards.Select(c => c.Designation));
        Assert.Equal(["B 1310 Li"], answer.Groups[1].Layers.Single(l => l.Layer == SearchLayer.Exact).Cards.Select(c => c.Designation));
        Assert.Null(Assert.Single(written.Groups).Reading!.Label);
        Assert.Equal(SearchKind.Size, size.Kind);
        Assert.Equal(["B 1350 Li"], size.Groups.Single().Layers.Single().Cards.Select(c => c.Designation));
    }

    private async Task<(HttpClient Admin, CategorySummary Category, CatalogTestData.Setup Setup)> ArrangeAsync()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        using var load = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        Assert.Equal(HttpStatusCode.OK, load.StatusCode);
        var profiles = (await admin.GetFromJsonAsync<List<BeltProfileSummary>>("/api/belt-profiles", Ct))!.ToDictionary(p => p.CanonicalCode);
        foreach (var (code, effective, outer) in new[] { ("SPC", 56m, 94m), ("B", 40m, 69m) })
        {
            var profile = profiles[code];
            using var save = await admin.PutAsJsonAsync($"/api/belt-profiles/{profile.Id}", new SaveBeltProfileRequest(
                profile.Code, profile.Kind, profile.Structure, profile.TopWidthMm, profile.HeightMm, profile.DefaultLengthType,
                effective, outer, profile.IsActive, profile.Note, profile.EquivalentProfileIds), Ct);
            Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        }

        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        return (admin, category, await admin.CreateSetupAsync());
    }

    private static async Task<SearchResponse> SearchAsync(HttpClient admin, CategorySummary category, string query) =>
        (await admin.GetFromJsonAsync<SearchResponse>($"/api/search?q={Uri.EscapeDataString(query)}&categoryId={category.Id}", Ct))!;
}
