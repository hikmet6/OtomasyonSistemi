using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// <c>GET /api/search</c> over the default dictionary (issue 08 acceptance examples): the layers of a full code, the
/// base code families, the conditional pairs, a Belirsiz card that moves up once its affix is defined, and the codes
/// read two ways. Each test has its own Rulman tree and searches inside it.
/// </summary>
public sealed class SearchLayersTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_6204_family_falls_into_its_layers()
    {
        var (admin, bearings) = await ArrangeAsync();
        foreach (var (brand, code) in new[]
        {
            ("SKF", "6204-2RSH"), ("FAG", "6204-C-2HRS"), ("NSK", "6204DDU"), ("NTN", "6204LLU"), ("Koyo", "6204-2RS"),
            ("SKF", "6204-2RSL"), ("NSK", "6204VV"), ("SKF", "6204 2RS C3"), ("SKF", "6204-2Z"), ("ORS", "6204"), ("ORS", "6204 ZZ C3"),
        })
        {
            await bearings.CardAsync(brand, code);
        }

        var answer = await SearchAsync(admin, bearings, "6204 2RS");

        var group = Assert.Single(answer.Groups);
        Assert.Null(group.Reading!.Label);
        Assert.Equal(["6204 2RS C3"], Codes(group, SearchLayer.SameBaseWithQuery));
        Assert.Equal(["6204-2RS", "6204-2RSH", "6204-C-2HRS", "6204DDU", "6204LLU"], Codes(group, SearchLayer.Exact).Order(StringComparer.Ordinal));
        Assert.Equal(["6204-2RSL", "6204VV"], Codes(group, SearchLayer.Conditional).Order(StringComparer.Ordinal));
        Assert.All(group.Layers.Single(l => l.Layer == SearchLayer.Conditional).Cards, c => Assert.Contains("MUHUR-2-TEMASSIZ", c.Reason, StringComparison.Ordinal));
        Assert.Equal(["6204", "6204 ZZ C3", "6204-2Z"], Codes(group, SearchLayer.SameBaseOther).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_token_being_typed_brings_the_contactless_seals_into_the_first_layer()
    {
        var (admin, bearings) = await ArrangeAsync();
        await bearings.CardAsync("SKF", "6204-2RSH");
        await bearings.CardAsync("SKF", "6204-2RSL");

        var typing = Assert.Single((await SearchAsync(admin, bearings, "6204 2R")).Groups);
        var written = Assert.Single((await SearchAsync(admin, bearings, "6204 2RS")).Groups);

        Assert.Equal(["6204-2RSH", "6204-2RSL"], Codes(typing, SearchLayer.Exact));
        Assert.Equal(["6204-2RSL"], Codes(written, SearchLayer.Conditional));
    }

    [Fact]
    public async Task Lower_case_reads_as_upper_case()
    {
        var (admin, bearings) = await ArrangeAsync();
        await bearings.CardAsync("ORS", "6204 ZZ C3");
        await bearings.CardAsync("SKF", "6204-2Z/C3");
        await bearings.CardAsync("NSK", "6204ZZC3");
        await bearings.CardAsync("ORS", "6204 ZZ");

        var group = Assert.Single((await SearchAsync(admin, bearings, "6204 zz c3")).Groups);

        Assert.Equal(["6204 ZZ C3", "6204-2Z/C3", "6204ZZC3"], Codes(group, SearchLayer.Exact).Order(StringComparer.Ordinal));
        Assert.Equal(["6204 ZZ"], Codes(group, SearchLayer.SameBaseOther));
    }

    [Fact]
    public async Task An_inch_fraction_code_is_not_the_code_without_its_slash()
    {
        var (admin, bearings) = await ArrangeAsync();
        await bearings.CardAsync("SKF", "62/22");
        await bearings.CardAsync("SKF", "6222");

        var fraction = await SearchAsync(admin, bearings, "62/22");
        var plain = await SearchAsync(admin, bearings, "6222");

        Assert.DoesNotContain("6222", AllCodes(fraction));
        Assert.DoesNotContain("62/22", AllCodes(plain));
    }

    [Fact]
    public async Task Angular_contact_codes_meet_in_the_first_layer_and_the_bare_base_code_lists_them_in_the_third()
    {
        var (admin, bearings) = await ArrangeAsync("Eğik Bilyalı");
        await bearings.CardAsync("SKF", "7206 BECBP");
        await bearings.CardAsync("NSK", "7206BW");
        await bearings.CardAsync("FAG", "7206-B-TVP");

        foreach (var query in new[] { "7206BW", "7206 B", "7206-B-TVP" })
        {
            var group = Assert.Single((await SearchAsync(admin, bearings, query)).Groups);
            var expected = new[] { "7206 BECBP", "7206-B-TVP", "7206BW" }.Where(c => c != query && CodeOf(query) != CodeOf(c));
            Assert.Superset(expected.ToHashSet(), Codes(group, SearchLayer.Exact).ToHashSet());
        }

        var bare = Assert.Single((await SearchAsync(admin, bearings, "7206")).Groups);
        Assert.Equal(["7206 BECBP", "7206-B-TVP", "7206BW"], Codes(bare, SearchLayer.SameBaseWithQuery).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_Belirsiz_card_moves_to_the_first_layer_once_its_affix_is_defined()
    {
        var (admin, bearings) = await ArrangeAsync("Oynak Makaralı");
        await bearings.CardAsync("SKF", "22210 E");
        await bearings.CardAsync("NSK", "22210EAXY9");

        var before = Assert.Single((await SearchAsync(admin, bearings, "22210 E")).Groups);
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("XY9", bearings.Setup.Category.ParentId!.Value));
        await factory.RecomputeAsync();
        var after = Assert.Single((await SearchAsync(admin, bearings, "22210 E")).Groups);

        Assert.Equal(["22210 E"], Codes(before, SearchLayer.Exact));
        var belirsiz = Assert.Single(before.Layers.Single(l => l.Layer == SearchLayer.SameBaseOther).Cards);
        Assert.Equal(("22210EAXY9", ParseStatus.Ambiguous), (belirsiz.Designation, belirsiz.ParseStatus));
        Assert.Equal(["22210 E", "22210EAXY9"], Codes(after, SearchLayer.Exact).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_conditional_base_code_pair_reaches_the_second_layer_both_ways()
    {
        var (admin, bearings) = await ArrangeAsync("Yataklı Rulman");
        await bearings.CardAsync("SKF", "UCP 205");
        await bearings.CardAsync("SKF", "SY 25 TF");

        var ucp = Assert.Single((await SearchAsync(admin, bearings, "UCP 205")).Groups);
        var sy = Assert.Single((await SearchAsync(admin, bearings, "SY 25 TF")).Groups);

        Assert.Equal(["UCP 205"], Codes(ucp, SearchLayer.Exact));
        Assert.Equal(["SY 25 TF"], Codes(ucp, SearchLayer.Conditional));
        Assert.Equal(["UCP 205"], Codes(sy, SearchLayer.Conditional));
    }

    [Fact]
    public async Task A_code_read_two_ways_gives_two_labelled_groups_with_the_card_as_tentative_in_both()
    {
        var (admin, bearings) = await ArrangeAsync();
        await bearings.CardAsync("SKF", "6082-RS");
        var ors = await bearings.CardAsync("ORS", "6082RS");
        await bearings.CardAsync("SKF", "6204-2RSH");

        var twoWays = await SearchAsync(admin, bearings, "6082RS");
        var oneWay = await SearchAsync(admin, bearings, "62042RS");
        var twoWaysToo = await SearchAsync(admin, bearings, "22062RS");

        Assert.Equal(["6082 · RS", "608 · 2RS"], twoWays.Groups.Where(g => g.Reading is not null).Select(g => g.Reading!.Label));
        Assert.All(twoWays.Groups.Where(g => g.Reading is not null), g =>
        {
            var tentative = g.Layers.Single(l => l.Layer == SearchLayer.Exact).Cards.Single(c => c.Id == ors.Id);
            Assert.True(tentative.Tentative);
        });
        Assert.Equal(["6082-RS", "6082RS"], Codes(twoWays.Groups[0], SearchLayer.Exact));
        var single = Assert.Single(oneWay.Groups);
        Assert.Null(single.Reading!.Label);
        Assert.Equal(["6204-2RSH"], Codes(single, SearchLayer.Exact));
        Assert.Equal(2, twoWaysToo.Groups.Count(g => g.Reading?.Label is not null));
    }

    [Fact]
    public async Task A_trailing_blank_reaches_the_reader_and_ends_the_token_being_typed()
    {
        // The client keeps the blank and the API reads it (review 08 M2).
        var (admin, bearings) = await ArrangeAsync();
        await bearings.CardAsync("SKF", "6204-2RSH");
        await bearings.CardAsync("SKF", "6204-2RSL");
        var query = new SearchQuery("  6204 2R ", CategoryId: bearings.Setup.Category.ParentId, Take: 200).ToQueryString();

        var ended = (await admin.GetFromJsonAsync<SearchResponse>($"/api/search?{query}", Ct))!;
        var typing = Assert.Single((await SearchAsync(admin, bearings, "6204 2R")).Groups);

        Assert.StartsWith("q=6204%202R%20&", query, StringComparison.Ordinal);
        Assert.Empty(Codes(ended.Groups.Single(g => g.Reading is not null), SearchLayer.Exact));
        Assert.Contains("Ek kodu tanımlı değil: 2R", ended.Notices);
        Assert.Equal(["6204-2RSH", "6204-2RSL"], Codes(typing, SearchLayer.Exact));
    }

    private async Task<(HttpClient Admin, EquivalenceTestData.Bearings Bearings)> ArrangeAsync(string categoryName = "Sabit Bilyalı")
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        return (admin, await admin.BearingsAsync(categoryName));
    }

    private static async Task<SearchResponse> SearchAsync(HttpClient admin, EquivalenceTestData.Bearings bearings, string query) =>
        (await admin.GetFromJsonAsync<SearchResponse>(
            $"/api/search?q={Uri.EscapeDataString(query)}&categoryId={bearings.Setup.Category.ParentId}&take=200", Ct))!;

    private static List<string> Codes(SearchGroup group, SearchLayer layer) =>
        [.. group.Layers.Single(l => l.Layer == layer).Cards.Select(c => c.Designation)];

    private static List<string> AllCodes(SearchResponse answer) =>
        [.. answer.Groups.SelectMany(g => g.Layers).SelectMany(l => l.Cards).Select(c => c.Designation)];

    private static string CodeOf(string code) => code.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
}
