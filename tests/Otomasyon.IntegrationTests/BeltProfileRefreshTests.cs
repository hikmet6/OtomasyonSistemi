using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A belt-profile save tells the search index once (review 08 platform N9): the dictionary version it raises already
/// reloads the definitions, the reference data with them.
/// </summary>
public sealed class BeltProfileRefreshTests(BeltProfileRefreshTests.CountingApiFactory factory) : IClassFixture<BeltProfileRefreshTests.CountingApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_profile_save_reloads_the_definitions_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        var before = factory.Counter.Refreshes;

        var profile = await admin.CreateBeltProfileAsync(new SaveBeltProfileRequest(CatalogTestData.NewProfileCode(), BeltKind.Timing, TopWidthMm: 100));
        var created = factory.Counter.Refreshes - before;
        using var again = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        var loaded = factory.Counter.Refreshes - before - created;

        Assert.NotNull(profile);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1, created);
        Assert.Equal(0, loaded);
    }

    /// <summary>The API with a listener that counts the definition reloads the feed asks for.</summary>
    public sealed class CountingApiFactory : OtomasyonApiFactory
    {
        internal RefreshCounter Counter { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<ICatalogChangeSubscriber>(Counter));
        }
    }

    internal sealed class RefreshCounter : ICatalogChangeSubscriber
    {
        private int refreshes;

        public int Refreshes => Volatile.Read(ref refreshes);

        public Task ProductsChangedAsync(IReadOnlyCollection<Guid> productIds) => Task.CompletedTask;

        public Task DefinitionsChangedAsync()
        {
            Interlocked.Increment(ref refreshes);
            return Task.CompletedTask;
        }

        public Task BaseCodeSavedAsync(Guid baseCodeId) => Task.CompletedTask;

        public Task ReferenceDataChangedAsync()
        {
            Interlocked.Increment(ref refreshes);
            return Task.CompletedTask;
        }
    }
}
