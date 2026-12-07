using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A full code read two ways in the live preview and in the Eşdeğerler panel (issue 08, closes 07 R3): both readings
/// with their own base code, key and equivalents; a code read one way has no readings.
/// </summary>
public sealed class EquivalenceReadingsEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_preview_shows_both_readings_of_a_code_read_two_ways()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();

        var twoWays = await PreviewAsync(admin, bearings, "6082RS");
        var oneWay = await PreviewAsync(admin, bearings, "62042RS");

        Assert.Equal(ParseStatus.Ambiguous, twoWays.Status);
        Assert.Equal(
            [("608 · 2RS", "608", "608|MUHUR-2"), ("6082 · RS", "6082", "6082|MUHUR-1")],
            twoWays.Readings!.Select(r => (r.Label, r.BaseCode, r.Key)));
        Assert.Equal(["2RS"], twoWays.Readings![0].Affixes.Select(a => a.Token));
        Assert.Null(oneWay.Readings);
        Assert.Equal("6204|MUHUR-2", oneWay.Key);
    }

    [Fact]
    public async Task The_equivalents_of_a_card_read_two_ways_come_per_reading()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var ors = await bearings.CardAsync("ORS", "6082RS");
        await bearings.CardAsync("SKF", "6082-RS");
        await bearings.CardAsync("FAG", "608-2RS");
        var plain = await bearings.CardAsync("SKF", "6204-2RSH");

        var twoWays = (await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{ors.Id}/equivalents", Ct))!;
        var oneWay = (await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{plain.Id}/equivalents", Ct))!;

        Assert.Equal(["608 · 2RS", "6082 · RS"], twoWays.Readings!.Select(r => r.Label));
        Assert.Equal(["608-2RS"], twoWays.Readings![0].Exact.Select(e => e.Designation));
        Assert.Equal(["6082-RS"], twoWays.Readings![1].Exact.Select(e => e.Designation));
        Assert.Empty(twoWays.Exact);
        Assert.Null(oneWay.Readings);
    }

    private static async Task<DesignationPreview> PreviewAsync(HttpClient admin, EquivalenceTestData.Bearings bearings, string designation) =>
        (await admin.GetFromJsonAsync<DesignationPreview>(
            $"/api/equivalence/parse?categoryId={bearings.Setup.Category.Id}&brandId={bearings.Brands["ORS"].Id}&designation={designation}", Ct))!;
}
