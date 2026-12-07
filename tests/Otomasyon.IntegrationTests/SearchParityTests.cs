using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// For plain text the search finds at least what the management list (<c>GET /api/products?q=</c>, SQL) finds: the
/// cards of its layers, its text group and its resolved identifier together hold every card of the list (issue 08).
/// </summary>
public sealed class SearchParityTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_card_the_management_list_finds_for_plain_text_is_in_the_search_answer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var setup = await admin.CreateSetupAsync();
        await bearings.CardAsync("SKF", "6204-2RSH");
        await bearings.CardAsync("FAG", "6204-C-2HRS");
        await bearings.CardAsync("ORS", "6204 ZZ C3");
        await bearings.CardAsync("NSK", "62042RS");
        await bearings.CardAsync("ORS", "6082RS");
        await admin.CreateProductAsync(setup.ProductRequest("PAR-LGMT 2/1", "SKF LGMT 2 Gres 1 kg"));
        await admin.CreateProductAsync(setup.ProductRequest("PAR-ÇELİK 12", "Çelik pim ıslak") with { AltCodes = [new("ALT-PAR-9", AltCodeKind.Old)] });
        await admin.CreateProductAsync(setup.ProductRequest("PAR-77") with { Barcodes = ["8690000777001"] });

        string[] queries =
        [
            "6204", "6204 2RS", "2RS", "6204-2RSH", "ZZ C3", "62042RS", "6082RS", "lgmt", "gres", "skf lgmt", "çelik", "CELIK", "islak",
            "ALT-PAR", "alt par 9", "PAR", "8690000777001", "PAR-77", "204",
        ];
        foreach (var query in queries)
        {
            var listed = (await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={Uri.EscapeDataString(query)}", Ct))!;
            var answer = (await admin.GetFromJsonAsync<SearchResponse>($"/api/search?q={Uri.EscapeDataString(query)}&take=200", Ct))!;
            var found = answer.Groups.SelectMany(g => g.Layers).SelectMany(l => l.Cards).Select(c => c.Id)
                .Concat(answer.Resolved?.Cards.Select(c => c.Id) ?? [])
                .ToHashSet();

            var missing = listed.Where(p => !found.Contains(p.Id)).Select(p => p.Designation).ToList();
            Assert.True(missing.Count == 0, $"'{query}': the search lacks {string.Join(", ", missing)}");
        }
    }
}
