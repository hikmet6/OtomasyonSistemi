using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A profile deleted while a base code is being saved with it, or a base code saved while its profile is being
/// deleted: the check before the save passed, the database foreign key refuses the save, and the user gets a 409.
/// </summary>
public sealed class BeltRaceTests : IClassFixture<BeltRaceTests.RaceFactory>, IDisposable
{
    private readonly RaceFactory factory;

    /// <summary>Each test starts, and leaves, with the hook disarmed, so a failed test cannot fire it in the next one.</summary>
    public BeltRaceTests(RaceFactory factory)
    {
        this.factory = factory;
        factory.Hook.Disarm();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => factory.Hook.Disarm();

    [Fact]
    public async Task A_base_code_whose_profile_is_deleted_before_it_is_saved_is_a_conflict()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var profile = await admin.CreateBeltProfileAsync(Narrow(CatalogTestData.NewProfileCode()));
        factory.Hook.BeforeNextSave(async () =>
        {
            using var deleted = await admin.DeleteAsync($"/api/belt-profiles/{profile.Id}", Ct);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        });

        using var response = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest($"{profile.Code} 2000", category.Id), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("profil", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_profile_that_gets_a_base_code_before_it_is_deleted_is_a_conflict()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var profile = await admin.CreateBeltProfileAsync(Narrow(CatalogTestData.NewProfileCode()));
        factory.Hook.BeforeNextSave(async () =>
        {
            using var created = await admin.PostAsJsonAsync("/api/base-codes", new SaveBaseCodeRequest($"{profile.Code} 2000", category.Id), Ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        });

        using var response = await admin.DeleteAsync($"/api/belt-profiles/{profile.Id}", Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("ana kod", await response.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/belt-profiles/{profile.Id}", Ct)).StatusCode);
    }

    private static SaveBeltProfileRequest Narrow(string code) =>
        new(code, BeltKind.Narrow, BeltStructure.Plain, 20, 16, BeltLengthType.Lw, 60, 100);

    /// <summary>Runs an action once, just before the next catalog save, as another user's request would.</summary>
    public sealed class SaveHook : SaveChangesInterceptor
    {
        private Func<Task>? _next;

        public void BeforeNextSave(Func<Task> action) => _next = action;

        public void Disarm() => _next = null;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _next, null) is { } action)
            {
                await action();
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    /// <summary>The API with <see cref="Hook"/> on the catalog context.</summary>
    public sealed class RaceFactory : OtomasyonApiFactory
    {
        public SaveHook Hook { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<CatalogDbContext>((_, options) => options.AddInterceptors(Hook)));
        }
    }
}
