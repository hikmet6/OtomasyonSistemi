using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Fix-round review N1: 50,000 cards that no change reaches, after thousands of scoped dictionary changes elsewhere
/// (a day of clearing the Tanımsız Ekler queue). The status must not scan every change for every card. Explicit: it runs
/// only when asked (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*EquivalenceStatusBenchmark" --explicit only</c>).
/// </summary>
public sealed class EquivalenceStatusBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int ChangeCount = 3_000;

    private const int BrandCount = 85;

    private const int BrandOnlyCount = 50;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task The_status_stays_quick_after_thousands_of_scoped_changes_that_reach_no_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await admin.LoadDefaultsAsync(new(null, CreateMissingRoots: true));
        var categories = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!;
        var deepGroove = Assert.Single(categories, c => c.Name == "Sabit Bilyalı");
        var elsewhere = categories.Where(c => c.Id != deepGroove.Id && !categories.Any(child => child.ParentId == c.Id)).Select(c => c.Id).ToList();
        var setup = (await admin.CreateSetupAsync()) with { Category = deepGroove };
        var template = await admin.CreateProductAsync(setup.ProductRequest("6204 2RS C3"));
        await EquivalenceRecomputeBenchmark.CloneAsync(factory, template.Id, await factory.VersionAsync());
        await factory.RecomputeAsync();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var versions = scope.ServiceProvider.GetRequiredService<EquivalenceVersions>();
            for (var i = 0; i < ChangeCount; i++)
            {
                await versions.RaiseAsync([new EquivalenceScope(elsewhere[i % elsewhere.Count], null)], Ct);
            }

            // Brand-scoped entries in every other category and brand edits (fix-round 2 review R1): about 1,000 reach rows.
            for (var i = 0; i < BrandCount; i++)
            {
                var brand = Guid.NewGuid();
                await versions.RaiseAsync([.. elsewhere.Select(c => new EquivalenceScope(c, brand))], Ct);
            }

            for (var i = 0; i < BrandOnlyCount; i++)
            {
                await versions.RaiseAsync([new EquivalenceScope(null, Guid.NewGuid())], Ct);
            }
        }

        await factory.RecomputeAsync();
        var wake = Stopwatch.StartNew();
        await factory.RecomputeAsync();
        wake.Stop();
        await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct);
        var clock = Stopwatch.StartNew();
        var status = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;
        clock.Stop();
        await using var read = factory.Services.CreateAsyncScope();
        var reach = await read.ServiceProvider.GetRequiredService<CatalogDbContext>().Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [catalog].[EquivalenceReaches]").SingleAsync(Ct);

        await File.WriteAllTextAsync(
            Path.Combine(Path.GetTempPath(), "otomasyon-status.txt"),
            $"STATUS with {EquivalenceRecomputeBenchmark.CardCount + 1} cards after {ChangeCount + BrandCount + BrandOnlyCount} scoped changes: {clock.Elapsed.TotalSeconds:0.00} s; empty recompute run {wake.Elapsed.TotalSeconds:0.00} s; reach rows {reach}", Ct);
        Assert.Equal(0, status.PendingCards);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"{clock.Elapsed.TotalSeconds:0.00} sn");
        Assert.True(wake.Elapsed < TimeSpan.FromSeconds(1), $"boş çalışma {wake.Elapsed.TotalSeconds:0.00} sn");
        Assert.True(reach > 900, $"{reach} satır");
    }
}
