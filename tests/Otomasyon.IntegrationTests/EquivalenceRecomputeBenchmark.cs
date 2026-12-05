using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The full recompute of 50,000 cards with the default dictionary (issue 07: about a minute). Explicit: it runs only
/// when asked (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*EquivalenceRecomputeBenchmark" --explicit only</c>).
/// </summary>
public sealed class EquivalenceRecomputeBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    internal const int CardCount = 50_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Fifty_thousand_cards_are_re_keyed_in_about_a_minute()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var brand in new[] { "SKF", "FAG", "NSK", "NTN", "Koyo", "Nachi" })
        {
            await admin.BrandAsync(brand);
        }

        await admin.LoadDefaultsAsync(new(null, CreateMissingRoots: true));
        var categories = await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct);
        var deepGroove = Assert.Single(categories!, c => c.Name == "Sabit Bilyalı");
        var setup = (await admin.CreateSetupAsync()) with { Category = deepGroove };
        var template = await admin.CreateProductAsync(setup.ProductRequest("6204 2RS C3"));
        await CloneAsync(factory, template.Id, await factory.VersionAsync());

        var clock = Stopwatch.StartNew();
        using var full = await admin.PostAsync("/api/equivalence/recompute", null, Ct);
        await factory.RecomputeAsync();
        clock.Stop();
        await using var read = factory.Services.CreateAsyncScope();
        var byStatus = await read.ServiceProvider.GetRequiredService<CatalogDbContext>().Products
            .GroupBy(p => p.ParseStatus).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(Ct);
        var status = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;

        TestContext.Current.TestOutputHelper?.WriteLine($"{CardCount + 1} kart {clock.Elapsed.TotalSeconds:0.0} sn; tanımsız ek {status.UndefinedAffixes}");
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "otomasyon-recompute.txt"), $"RECOMPUTE {CardCount + 1} cards in {clock.Elapsed.TotalSeconds:0.0} s; undefined affixes {status.UndefinedAffixes}; {string.Join(", ", byStatus.Select(s => $"{s.Key} {s.Count}"))}", Ct);
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        Assert.Equal(0, status.PendingCards);
        Assert.True(byStatus.Single(s => s.Key == ParseStatus.Parsed).Count > CardCount / 2);
    }

    /// <summary>Copies the card <see cref="CardCount"/> times with realistic full codes (several families, sealed/shielded, clearance).</summary>
    internal static async Task CloneAsync(OtomasyonApiFactory factory, Guid templateId, long version)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        var columns = await db.Database.SqlQueryRaw<string>(
            "SELECT name AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID('catalog.Products') AND is_computed = 0 AND system_type_id <> 189")
            .ToListAsync(Ct);
        const string designation =
            "CONCAT(CASE n % 5 WHEN 0 THEN '60' WHEN 1 THEN '62' WHEN 2 THEN '63' WHEN 3 THEN '160' ELSE '618' END, " +
            "RIGHT(CONCAT('0', n % 20), 2), ' ', " +
            "CASE n % 7 WHEN 0 THEN 'ZZ' WHEN 1 THEN '2RS C3' WHEN 2 THEN '-2Z' WHEN 3 THEN '2RS1' WHEN 4 THEN 'DDU C3' WHEN 5 THEN 'LLU' ELSE 'XQ' END)";
        var values = columns.Select(c => c switch
        {
            "Id" => "NEWID()",
            "InternalCode" => "CONCAT('BENCH-', n)",
            "Designation" or "NormalizedDesignation" => designation,
            "KeyVersion" => version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => $"t.[{c}]",
        });
        var sql =
            $"WITH numbers AS (SELECT TOP ({CardCount}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b) " +
            $"INSERT INTO catalog.Products ({string.Join(", ", columns.Select(c => $"[{c}]"))}) " +
            $"SELECT {string.Join(", ", values)} FROM catalog.Products t CROSS JOIN numbers WHERE t.Id = '{templateId}'";
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }
}
