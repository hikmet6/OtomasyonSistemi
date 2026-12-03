using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>The equivalence tables as the migration leaves them.</summary>
public sealed class EquivalenceStorageTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_writes_the_single_version_row()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        var state = await db.EquivalenceStates.AsNoTracking().SingleAsync(Ct);

        Assert.Equal(EquivalenceState.SingleId, state.Id);
        Assert.True(state.Version >= 0);
    }

    [Fact]
    public async Task A_class_relation_is_kept_in_one_order_only()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        db.EquivalenceClassRelations.Add(new EquivalenceClassRelation { Id = Guid.CreateVersion7(), ClassA = "ZZZ", ClassB = "AAA" });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }
}
