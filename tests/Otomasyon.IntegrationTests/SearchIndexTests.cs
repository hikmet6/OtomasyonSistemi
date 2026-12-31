using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The search index in memory (issue 08): built at startup, kept current by the change feed inside the request that
/// saved, equal to a fresh build after any sequence of changes, and rebuilt by the drift check.
/// </summary>
public sealed class SearchIndexTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ICatalogSearchIndex Index => factory.Services.GetRequiredService<ICatalogSearchIndex>();

    private IReadOnlyCollection<Guid> ByCode(string designation) => Index.Read(d => d.ByDesignation(CodeNormalizer.Normalize(designation)).ToList());

    [Fact]
    public async Task A_saved_card_is_in_the_index_when_the_save_answers()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await Index.WaitIdleAsync();

        var card = await admin.CreateProductAsync(setup.ProductRequest("IDX-1001 2RS") with { Barcodes = ["IDX8690001"], AltCodes = [new("IDX-ALT-1", AltCodeKind.Oem)] });

        Assert.Contains(card.Id, ByCode("IDX-1001 2RS"));
        Assert.Equal(card.Id, Index.Read(d => d.ByBarcode(IdentifierKeys.Barcode("idx8690001"))));
        Assert.Equal(card.Id, Index.Read(d => d.ByInternalCode(IdentifierKeys.InternalCode(card.InternalCode.ToLowerInvariant()))));
        Assert.Contains(card.Id, Index.Read(d => d.ByAltCode(IdentifierKeys.AltCode("idx alt 1")).ToList()));
    }

    [Fact]
    public async Task A_changed_full_code_is_found_and_the_old_one_is_not()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await Index.WaitIdleAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("IDX-2001"));

        using var response = await admin.PutAsJsonAsync($"/api/products/{card.Id}", setup.ProductRequest("IDX-2002"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(card.Id, ByCode("IDX-2001"));
        Assert.Contains(card.Id, ByCode("IDX-2002"));
    }

    [Fact]
    public async Task A_base_code_saved_on_its_screen_and_a_size_role_change_reach_the_index()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await Index.WaitIdleAsync();
        var category = await admin.CreateCategoryAsync(attributes:
        [
            new(null, "İç çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Bore),
            new(null, "Dış çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Outer),
            new(null, "Genişlik", "mm", AttributeValueType.Number, true, true),
        ]);
        var (bore, outer, width) = (category.Attributes[0].Id, category.Attributes[1].Id, category.Attributes[2].Id);

        var saved = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(
            "IDX6204", category.Id, [new(bore, 20, null), new(outer, 47, null), new(width, 14, null)]));

        Assert.Equal((20m, 47m, (decimal?)null), Index.Read(d => d.Base(saved.Id) is { } b ? (b.Bore!.Value, b.Outer!.Value, b.Width) : default));
        Assert.Contains(saved.Id, Index.Read(d => d.BasesBySize(20, 47).ToList()));

        using var response = await admin.PutAsJsonAsync($"/api/categories/{category.Id}", new SaveCategoryRequest(
            category.Name,
            category.CodePrefix,
            Attributes: [.. category.Attributes.Select(a => new SaveAttributeRequest(
                a.Id, a.Name, a.Unit, a.ValueType, a.IncludedInBaseCode, a.IsSearchable, a.Id == width ? AttributeSizeRole.Width : a.SizeRole))]), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(14m, Index.Read(d => d.Base(saved.Id)!.Width));
    }

    [Fact]
    public async Task A_card_written_straight_to_the_database_is_taken_in_by_the_drift_check()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var template = await admin.CreateProductAsync(setup.ProductRequest("IDX-3001"));
        await Index.WaitIdleAsync();
        var id = Guid.CreateVersion7();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var source = await db.Products.AsNoTracking().SingleAsync(p => p.Id == template.Id, Ct);
            db.Products.Add(new Product
            {
                Id = id, CompanyId = source.CompanyId, InternalCode = "IDXSQL-1", CategoryId = source.CategoryId, BrandId = source.BrandId,
                Designation = "IDX-3002", NormalizedDesignation = "IDX3002", Name = "Doğrudan", UnitId = source.UnitId,
                RowVersion = ProductRules.NewRowVersion(), EquivalenceRootCategoryId = source.EquivalenceRootCategoryId, ParseStatus = source.ParseStatus,
            });
            await db.SaveChangesAsync(Ct);
        }

        Assert.Empty(ByCode("IDX-3002"));
        Assert.True(await Index.CheckDriftAsync(Ct));
        Assert.Contains(id, ByCode("IDX-3002"));
        Assert.False(await Index.CheckDriftAsync(Ct));
    }

    [Fact]
    public async Task Names_sizes_and_barcodes_written_straight_to_the_database_are_taken_in_by_the_drift_check()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("IDX-6001"));
        var category = await admin.CreateCategoryAsync(attributes:
        [
            new(null, "İç çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Bore),
            new(null, "Dış çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Outer),
        ]);
        var saved = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(
            "IDX6001", category.Id, [new(category.Attributes[0].Id, 20, null), new(category.Attributes[1].Id, 47, null)]));
        await Index.WaitIdleAsync();
        Assert.False(await Index.CheckDriftAsync(Ct));

        async Task WriteAsync(Func<CatalogDbContext, Task> write)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await write(scope.ServiceProvider.GetRequiredService<CatalogDbContext>());
        }

        // Each of these bypasses the change feed and leaves the card signature as it was (review 08 M7).
        await WriteAsync(db => db.Brands.Where(b => b.Id == setup.Brand.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, "Doğrudan Marka"), Ct));
        Assert.True(await Index.CheckDriftAsync(Ct));
        Assert.Equal("Doğrudan Marka", Index.Read(d => d.Brands[setup.Brand.Id].Name));

        await WriteAsync(db => db.BaseCodeValues.Where(v => v.BaseCodeId == saved.Id && v.AttributeId == category.Attributes[0].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.NumberValue, 25m), Ct));
        Assert.True(await Index.CheckDriftAsync(Ct));
        Assert.Equal(25m, Index.Read(d => d.Base(saved.Id)!.Bore));

        await WriteAsync(async db =>
        {
            db.Add(new ProductBarcode { Id = Guid.CreateVersion7(), ProductId = card.Id, Barcode = "IDX8696001" });
            await db.SaveChangesAsync(Ct);
        });
        Assert.True(await Index.CheckDriftAsync(Ct));
        Assert.Equal(card.Id, Index.Read(d => d.ByBarcode(IdentifierKeys.Barcode("IDX8696001"))));

        Assert.False(await Index.CheckDriftAsync(Ct));
    }

    [Fact]
    public async Task A_refresh_that_fails_when_it_is_applied_again_after_a_rebuild_marks_the_index_dirty()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("IDX-7001"));
        var scopes = new GatedScopes(factory.Services.GetRequiredService<IServiceScopeFactory>());
        using var index = new CatalogSearchIndex(
            scopes, factory.Services.GetRequiredService<EquivalenceSnapshots>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<CatalogSearchIndex>.Instance);
        await index.RebuildAsync(Ct);

        // A rebuild waits at its read; a card refresh comes meanwhile and is noted; applying it again then fails (review 08 M6).
        var held = scopes.HoldNext();
        var rebuild = Task.Run(() => index.RebuildAsync(Ct), Ct);
        await held.Reached.WaitAsync(Ct);
        await index.ProductsChangedAsync([card.Id]);
        scopes.FailNext();
        held.Release();
        await rebuild;

        Assert.True(index.IsDirty);
        Assert.True(await index.CheckDriftAsync(Ct));
        Assert.False(index.IsDirty);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(2026)]
    public async Task Any_sequence_of_changes_leaves_the_index_as_a_fresh_build_would(int seed)
    {
        var random = new Random(seed);
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var category = await admin.CreateCategoryAsync(attributes:
        [
            new(null, "İç çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Bore),
            new(null, "Dış çap", "mm", AttributeValueType.Number, true, true, AttributeSizeRole.Outer),
        ]);
        await Index.WaitIdleAsync();

        string[] codes = ["6204 2RS", "6204-2RSH", "6204 ZZ C3", "6082RS", "22210 EAXY9", "6806", "7206 B", "6204", "62042RS", "UCP 205", "XQ 99"];
        var brands = bearings.Brands.Values.ToList();
        var cards = new List<ProductSummary>();
        for (var step = 0; step < 30; step++)
        {
            switch (random.Next(7))
            {
                case 0 or 1:
                    cards.Add(await bearings.CardAsync(brands[random.Next(brands.Count)].Name, codes[random.Next(codes.Length)]));
                    break;
                case 2 when cards.Count > 0:
                    var card = cards[random.Next(cards.Count)];
                    using (var update = await admin.PutAsJsonAsync($"/api/products/{card.Id}", bearings.Setup.ProductRequest(codes[random.Next(codes.Length)]) with
                    {
                        BrandId = card.BrandId,
                        Name = $"Ad {random.Next(100)}",
                        IsActive = random.Next(3) > 0,
                        Barcodes = [$"IDXB{seed}{step}"],
                        AltCodes = [new($"IDX-ALT-{step}", AltCodeKind.Old)],
                    }, Ct))
                    {
                        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
                    }

                    break;
                case 3:
                    await admin.CreateAffixAsync(EquivalenceTestData.Affix($"XY{random.Next(10)}{step}", bearings.Setup.Category.Id, "IDX-SINIF"));
                    await factory.RecomputeAsync();
                    break;
                case 4:
                    await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest(
                        $"IDX{seed}{step}", category.Id, [new(category.Attributes[0].Id, random.Next(10, 40), null), new(category.Attributes[1].Id, random.Next(40, 90), null)]));
                    break;
                case 5:
                    using (var rename = await admin.PutAsJsonAsync($"/api/brands/{bearings.Setup.Brand.Id}", new SaveBrandRequest(CatalogTestData.NewName("Marka")), Ct))
                    {
                        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
                    }

                    break;
                case 6 when cards.Count > 1:
                    using (var pair = await admin.PostAsJsonAsync("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(
                        cards[0].Id, cards[^1].Id, EquivalenceOverrideKind.Equivalent, null), Ct))
                    {
                        Assert.True(pair.IsSuccessStatusCode || pair.StatusCode == HttpStatusCode.BadRequest);
                    }

                    break;
            }
        }

        await factory.RecomputeAsync();
        await Index.WaitIdleAsync();
        var updated = Index.Snapshot();

        await Index.RebuildAsync(Ct);

        Assert.Equal(Index.Snapshot(), updated);
    }

    [Fact]
    public async Task A_subscriber_that_fails_does_not_fail_the_save()
    {
        await using var failing = new FailingSubscriberFactory();
        using var admin = await failing.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var index = failing.Services.GetRequiredService<ICatalogSearchIndex>();
        await index.WaitIdleAsync();

        var card = await admin.CreateProductAsync(setup.ProductRequest("IDX-4001"));

        Assert.Contains(card.Id, index.Read(d => d.ByDesignation("IDX4001").ToList()));
    }

    [Fact]
    public async Task A_search_sends_no_query_to_the_catalog_tables()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("IDX-5001 2RS") with { Barcodes = ["IDX8695001"] });
        await Index.WaitIdleAsync();
        var database = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")!;

        int searchCommands, resolveCommands, listCommands;
        using (var counter = new CatalogCommandCounter(new SqlConnectionStringBuilder(database).InitialCatalog))
        {
            using var search = await admin.GetAsync("/api/search?q=IDX-5001%202RS", Ct);
            using var barcode = await admin.GetAsync("/api/search?q=IDX8695001", Ct);
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
            Assert.Equal(HttpStatusCode.OK, barcode.StatusCode);
            searchCommands = counter.Count;

            using var resolve = await admin.GetAsync($"/api/search/resolve?code={card.InternalCode}", Ct);
            Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
            resolveCommands = counter.Count - searchCommands;

            using var list = await admin.GetAsync("/api/products?q=IDX-5001", Ct);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            listCommands = counter.Count - searchCommands - resolveCommands;
        }

        Assert.Equal((0, 0), (searchCommands, resolveCommands));
        Assert.True(listCommands > 0, "The counter sees the management list's queries.");
    }

    /// <summary>Counts the commands any <see cref="CatalogDbContext"/> of the test's database sends while it lives.</summary>
    private sealed class CatalogCommandCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string database;
        private readonly IDisposable all;
        private readonly List<IDisposable> listeners = [];
        private int count;

        public CatalogCommandCounter(string database)
        {
            this.database = database;
            all = DiagnosticListener.AllListeners.Subscribe(this);
        }

        public int Count => Volatile.Read(ref count);

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                lock (listeners)
                {
                    listeners.Add(value.Subscribe(this));
                }
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == RelationalEventId.CommandExecuting.Name
                && value.Value is CommandEventData { Context: CatalogDbContext context }
                && string.Equals(context.Database.GetDbConnection().Database, database, StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref count);
            }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void Dispose()
        {
            all.Dispose();
            lock (listeners)
            {
                listeners.ForEach(l => l.Dispose());
            }
        }
    }

    /// <summary>Scopes of the app; the next one can be held until released, or made to fail.</summary>
    private sealed class GatedScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private Hold? hold;
        private bool fail;

        public Hold HoldNext() => hold = new Hold();

        public void FailNext() => fail = true;

        public IServiceScope CreateScope()
        {
            if (Interlocked.Exchange(ref hold, null) is { } waiting)
            {
                waiting.Reached.Release();
                waiting.Go.Wait();
                return inner.CreateScope();
            }

            if (fail)
            {
                fail = false;
                throw new InvalidOperationException("Veritabanına ulaşılamadı.");
            }

            return inner.CreateScope();
        }

        public sealed class Hold
        {
            public SemaphoreSlim Reached { get; } = new(0, 1);

            public ManualResetEventSlim Go { get; } = new();

            public void Release() => Go.Set();
        }
    }

    private sealed class FailingSubscriberFactory : OtomasyonApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<ICatalogChangeSubscriber, FailingSubscriber>());
        }
    }

    private sealed class FailingSubscriber : ICatalogChangeSubscriber
    {
        public Task ProductsChangedAsync(IReadOnlyCollection<Guid> productIds) => throw new InvalidOperationException("Abone düştü.");

        public Task DefinitionsChangedAsync() => throw new InvalidOperationException("Abone düştü.");

        public Task BaseCodeSavedAsync(Guid baseCodeId) => throw new InvalidOperationException("Abone düştü.");

        public Task ReferenceDataChangedAsync() => throw new InvalidOperationException("Abone düştü.");
    }
}
