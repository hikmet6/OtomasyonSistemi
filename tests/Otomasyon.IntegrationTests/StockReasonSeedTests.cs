using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The reason seed per scope (issue 12): a scope with no reasons gets its starting list, once; a scope the owner already
/// has (and edited) is never touched. A company seeded by issue 11 gets the count difference reasons on the next start.
/// </summary>
public sealed class StockReasonSeedTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_count_difference_reasons_are_seeded_with_their_order_and_note()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var reasons = await db.StockReasons.AsNoTracking().Where(r => r.Scope == StockReasonScope.CountDifference)
            .OrderBy(r => r.SortOrder).Select(r => new { r.Name, r.SortOrder, r.RequiresNote, r.IsActive }).ToListAsync(Ct);

        Assert.Equal(
            [("Sayım farkı", 10, false), ("Açılış stoğundaki hata", 20, false), ("Diğer", 900, true)],
            reasons.Select(r => (r.Name, r.SortOrder, r.RequiresNote)));
        Assert.All(reasons, r => Assert.True(r.IsActive));
    }

    [Fact]
    public async Task A_company_seeded_before_gets_a_missing_scope_once_and_its_own_scopes_stay_as_edited()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var seeder = scope.ServiceProvider.GetRequiredService<StockReasonSeeder>();

        // The company as issue 11 left it: its scopes seeded, one reason renamed and one retired; no count reasons yet.
        await db.StockReasons.Where(r => r.Scope == StockReasonScope.CountDifference).ExecuteDeleteAsync(Ct);
        await db.StockReasons.Where(r => r.Scope == StockReasonScope.Waste && r.Name == "Kayıp")
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.IsActive, false), Ct);
        var before = await db.StockReasons.AsNoTracking().Where(r => r.Scope != StockReasonScope.CountDifference)
            .Select(r => new { r.Id, r.Name, r.IsActive, r.SortOrder }).OrderBy(r => r.Id).ToListAsync(Ct);

        await seeder.SeedAsync(Ct);
        await seeder.SeedAsync(Ct);

        var after = await db.StockReasons.AsNoTracking().Where(r => r.Scope != StockReasonScope.CountDifference)
            .Select(r => new { r.Id, r.Name, r.IsActive, r.SortOrder }).OrderBy(r => r.Id).ToListAsync(Ct);
        Assert.Equal(before, after);
        Assert.Equal(3, await db.StockReasons.CountAsync(r => r.Scope == StockReasonScope.CountDifference, Ct));
        Assert.False(await db.StockReasons.Where(r => r.Name == "Kayıp").Select(r => r.IsActive).SingleAsync(Ct));
    }

    [Fact]
    public async Task Two_seeders_at_once_write_a_missing_scope_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockReasons
                .Where(r => r.Scope == StockReasonScope.CountDifference).ExecuteDeleteAsync(Ct);
        }

        await StartLine.RunAsync(4, async _ =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<StockReasonSeeder>().SeedAsync(Ct);
            return true;
        });

        await using var check = factory.Services.CreateAsyncScope();
        Assert.Equal(3, await check.ServiceProvider.GetRequiredService<InventoryDbContext>().StockReasons
            .CountAsync(r => r.Scope == StockReasonScope.CountDifference, Ct));
    }
}
