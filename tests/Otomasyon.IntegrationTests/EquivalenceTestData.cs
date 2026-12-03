using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.IntegrationTests;

/// <summary>Equivalence records through the API, and a way to let the background recompute finish.</summary>
internal static class EquivalenceTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The brand with this name, opened when the test database does not have it yet (brand names are unique).</summary>
    public static async Task<BrandSummary> BrandAsync(this HttpClient admin, string name)
    {
        var brands = await admin.GetFromJsonAsync<List<BrandSummary>>($"/api/brands?q={Uri.EscapeDataString(name)}", Ct);
        return brands!.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? await admin.CreateBrandAsync(name);
    }

    public static async Task<LoadEquivalenceDefaultsResult> LoadDefaultsAsync(this HttpClient admin, LoadEquivalenceDefaultsRequest request)
    {
        using var response = await admin.PostAsJsonAsync("/api/equivalence/load-defaults", request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoadEquivalenceDefaultsResult>(Ct))!;
    }

    public static Task<AffixDefinitionSummary> CreateAffixAsync(this HttpClient admin, SaveAffixDefinitionRequest request) =>
        admin.PostAsync<AffixDefinitionSummary>("/api/affixes", request);

    public static SaveAffixDefinitionRequest Affix(string token, Guid categoryId, params string[] classes) =>
        new(token, AffixPosition.Suffix, categoryId, null, classes, classes.Length > 0 ? AffixEffect.Determining : AffixEffect.Neutral);

    /// <summary>Runs the background recompute until no card is pending (it waits for a run already going).</summary>
    public static Task<int> RecomputeAsync(this OtomasyonApiFactory factory) =>
        factory.Services.GetRequiredService<EquivalenceRecomputeService>().RunPendingAsync(Ct);

    public static async Task<ProductSummary> CardAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<ProductSummary>($"/api/products/{id}", Ct))!;

    public static async Task<long> VersionAsync(this OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<EquivalenceVersions>().CurrentAsync(Ct);
    }
}
