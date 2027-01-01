using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>A replay of a large keyed posting (14's import chunks) asks the catalog for a unit factor once per card and unit.</summary>
public sealed class StockReplayCatalogTests(CountingCatalogApiFactory factory) : IClassFixture<CountingCatalogApiFactory>
{
    [Fact]
    public async Task A_replay_asks_each_card_and_unit_once_and_never_for_the_base_unit()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        await world.ReceiveAsync(product.Id, "A-01", 200);
        var lines = Enumerable.Range(0, 6)
            .Select(i => new PostingLine(product.Id, 1, i % 2 == 0 ? box.Id : world.Piece.Id, From: new StockSource(BinId: world.Bin("A-01").Id)))
            .ToList();
        var request = new PostingRequest(MovementKind.Sale, lines, Guid.NewGuid().ToString("N"));
        await world.PostedAsync(request);

        var before = factory.FactorCalls;
        var again = await world.PostedAsync(request);

        Assert.True(again.AlreadyPosted);
        Assert.Equal([0, 1, 2, 3, 4, 5], again.Lines.Select(l => l.RequestLineIndex));
        Assert.Equal(1, factory.FactorCalls - before);
    }
}

/// <summary>The API with the product catalog wrapped to count its unit factor lookups.</summary>
public sealed class CountingCatalogApiFactory : OtomasyonApiFactory
{
    private int factorCalls;

    public int FactorCalls => Volatile.Read(ref factorCalls);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            var original = services.Last(d => d.ServiceType == typeof(IProductCatalog));
            services.Remove(original);
            services.AddScoped<IProductCatalog>(provider =>
                new CountingCatalog((IProductCatalog)ActivatorUtilities.CreateInstance(provider, original.ImplementationType!), this));
        });
    }

    private sealed class CountingCatalog(IProductCatalog inner, CountingCatalogApiFactory owner) : IProductCatalog
    {
        public Task<ProductInfo?> FindAsync(Guid productId, CancellationToken cancellationToken = default) => inner.FindAsync(productId, cancellationToken);

        public Task<bool> IsActiveAsync(Guid productId, CancellationToken cancellationToken = default) => inner.IsActiveAsync(productId, cancellationToken);

        public Task<IReadOnlyDictionary<Guid, ProductInfo>> FindManyAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default) =>
            inner.FindManyAsync(productIds, cancellationToken);

        public Task<IReadOnlyList<ProductInfo>> FindByCodeAsync(string code, CancellationToken cancellationToken = default) =>
            inner.FindByCodeAsync(code, cancellationToken);

        public Task<decimal?> GetUnitFactorAsync(Guid productId, Guid unitId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref owner.factorCalls);
            return inner.GetUnitFactorAsync(productId, unitId, cancellationToken);
        }

        public Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, decimal>>> GetUnitFactorsAsync(
            IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref owner.factorCalls);
            return inner.GetUnitFactorsAsync(productIds, cancellationToken);
        }

        public Task<IReadOnlyList<ProductUnitInfo>> GetUnitsAsync(Guid productId, CancellationToken cancellationToken = default)
        {
            return inner.GetUnitsAsync(productId, cancellationToken);
        }

        public Task<IReadOnlyDictionary<Guid, string>> GetUnitNamesAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken cancellationToken = default)
        {
            return inner.GetUnitNamesAsync(unitIds, cancellationToken);
        }

        public Task<IReadOnlyDictionary<Guid, string>> GetBrandNamesAsync(IReadOnlyCollection<Guid> brandIds, CancellationToken cancellationToken = default)
        {
            return inner.GetBrandNamesAsync(brandIds, cancellationToken);
        }

        public Task<IReadOnlyDictionary<Guid, CategoryReference>> GetCategoriesAsync(CancellationToken cancellationToken = default) =>
            inner.GetCategoriesAsync(cancellationToken);

        public Task<IReadOnlyDictionary<Guid, string>> GetEquivalenceGroupNamesAsync(
            IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken = default) =>
            inner.GetEquivalenceGroupNamesAsync(groupIds, cancellationToken);

        public Task<IReadOnlyList<ProductLevel>> ListLocationLevelsAsync(
            IReadOnlyCollection<Guid> branchIds, string? text, CancellationToken cancellationToken = default) =>
            inner.ListLocationLevelsAsync(branchIds, text, cancellationToken);
    }
}
