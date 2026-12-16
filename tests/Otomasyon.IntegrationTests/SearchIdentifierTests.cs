using System.Globalization;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Identifiers in <c>GET /api/search</c> and <c>GET /api/search/resolve</c> (issue 08): barcode, internal code in any case
/// and without its hyphen, an alternative code that several cards share, and a bin label the catalog only recognises.
/// </summary>
public sealed class SearchIdentifierTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_barcode_resolves_its_card_and_lists_its_equivalents_without_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var card = await admin.CreateProductAsync(bearings.Setup.ProductRequest("6204-2RSH") with
        {
            BrandId = bearings.Brands["SKF"].Id, Barcodes = ["8690000000999"],
        });
        await bearings.CardAsync("FAG", "6204-C-2HRS");

        var answer = (await admin.GetFromJsonAsync<SearchResponse>("/api/search?q=8690000000999", Ct))!;

        Assert.Equal(SearchKind.Identifier, answer.Kind);
        Assert.Equal(SearchMatch.Barcode, answer.Resolved!.By);
        Assert.Equal(card.Id, Assert.Single(answer.Resolved.Cards).Id);
        var exact = answer.Groups.Single().Layers.Single(l => l.Layer == SearchLayer.Exact).Cards;
        Assert.Equal(["6204-C-2HRS"], exact.Select(c => c.Designation));
    }

    [Fact]
    public async Task An_internal_code_resolves_in_lower_case_and_without_its_hyphen()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("IDN-100"));
        var written = card.InternalCode.ToLowerInvariant().Replace("-", string.Empty, StringComparison.Ordinal);

        var answer = (await admin.GetFromJsonAsync<SearchResponse>($"/api/search?q={written}", Ct))!;
        var resolved = (await admin.GetFromJsonAsync<SearchResolveResult>($"/api/search/resolve?code={written}", Ct))!;

        Assert.Equal((SearchMatch.InternalCode, card.Id), (answer.Resolved!.By, answer.Resolved.Cards.Single().Id));
        Assert.Equal((SearchResolveKind.Product, SearchMatch.InternalCode), (resolved.Kind, resolved.By));
        Assert.Equal([card.Id], resolved.ProductIds);
    }

    [Fact]
    public async Task An_alternative_code_of_several_cards_resolves_to_all_of_them()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var first = await admin.CreateProductAsync(setup.ProductRequest("IDN-200") with { AltCodes = [new("OEM-77 A", AltCodeKind.Oem)] });
        var second = await admin.CreateProductAsync(setup.ProductRequest("IDN-201") with { AltCodes = [new("oem 77a", AltCodeKind.Supplier)] });

        var answer = (await admin.GetFromJsonAsync<SearchResponse>("/api/search?q=OEM77A", Ct))!;
        var resolved = (await admin.GetFromJsonAsync<SearchResolveResult>("/api/search/resolve?code=oem-77-a", Ct))!;

        Assert.Equal(SearchMatch.AltCode, answer.Resolved!.By);
        Assert.Equal(new[] { first.Id, second.Id }.Order(), answer.Resolved.Cards.Select(c => c.Id).Order());
        Assert.Equal((SearchResolveKind.Products, SearchMatch.AltCode), (resolved.Kind, resolved.By));
        Assert.Equal(new[] { first.Id, second.Id }.Order(), resolved.ProductIds.Order());
    }

    [Fact]
    public async Task A_bin_label_is_recognised_without_looking_the_bin_up_and_an_unknown_code_is_none()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var bin = (await admin.GetFromJsonAsync<SearchResolveResult>("/api/search/resolve?code=b:magaza:ab01", Ct))!;
        var none = (await admin.GetFromJsonAsync<SearchResolveResult>("/api/search/resolve?code=YOK-BOYLE-BIR-KOD", Ct))!;

        Assert.Equal((SearchResolveKind.Bin, "MAGAZA", "AB01"), (bin.Kind, bin.BranchCode, bin.BinCode));
        Assert.Equal((SearchResolveKind.None, 0), (none.Kind, none.ProductIds.Count));
    }

    [Fact]
    public void Identifiers_are_upper_cased_the_invariant_way_in_a_turkish_culture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            Assert.Equal("ABCI-1", IdentifierKeys.Barcode(" abci-1 "));
            Assert.Equal(IdentifierKeys.InternalCode("RSI-000001"), IdentifierKeys.InternalCode("rsi-000001"));
            Assert.DoesNotContain('İ', IdentifierKeys.InternalCode("rsi-000001"));
            Assert.True(IdentifierKeys.TryBinLabel("b:izmir:ic01", out var branchCode, out var binCode));
            Assert.Equal(("IZMIR", "IC01"), (branchCode, binCode));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
