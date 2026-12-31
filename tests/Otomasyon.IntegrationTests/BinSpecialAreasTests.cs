using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Every location has the five special areas: opened when the location is created, filled in at startup and on
/// listing if missing (self-repair), and never changed or deleted.
/// </summary>
public sealed class BinSpecialAreasTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AreaCodes = ["GELENLER", "GIDECEKLER", "AYRILANLAR", "HASARLI", "YOLDAKI"];

    [Fact]
    public async Task A_new_location_has_its_five_areas_at_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var branch = await CreateBranchAsync(admin, "ALAN-1");

        // Read without the listing endpoint, which would repair them: the location hook opened them.
        Assert.Equal(AreaCodes, (await StoredAsync(branch.Id)).Select(b => b.Code));
    }

    [Fact]
    public async Task Areas_come_first_then_shelves()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ALAN-2");
        await CreateBinAsync(admin, branch.Id, "AA1");

        var bins = await ListAsync(admin, branch.Id);

        Assert.Equal([.. AreaCodes, "AA1"], bins.Select(b => b.Code));
        Assert.Equal(
            [BinKind.Incoming, BinKind.Outgoing, BinKind.Reserved, BinKind.Damaged, BinKind.InTransit, BinKind.Shelf],
            bins.Select(b => b.Kind));
        Assert.All(bins, b => Assert.True(b.IsActive));
    }

    [Fact]
    public async Task The_reserved_area_is_enabled_only_where_the_location_keeps_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ALAN-3", hasReservedArea: false);

        var before = (await ListAsync(admin, branch.Id)).Single(b => b.Kind == BinKind.Reserved);
        using var update = await admin.PutAsJsonAsync(
            $"/api/branches/{branch.Id}", new UpdateBranchRequest(branch.Name, branch.Type, HasReservedArea: true), Ct);
        var after = (await ListAsync(admin, branch.Id)).Single(b => b.Kind == BinKind.Reserved);

        Assert.False(before.Enabled);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.True(after.Enabled);
        Assert.All((await ListAsync(admin, branch.Id)).Where(b => b.Kind != BinKind.Reserved), b => Assert.True(b.Enabled));
    }

    [Fact]
    public async Task Listing_a_location_fills_in_areas_that_went_missing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ALAN-4");
        await DeleteAreasAsync(branch.Id, BinKind.Outgoing, BinKind.InTransit);

        var bins = await ListAsync(admin, branch.Id);

        Assert.Equal(AreaCodes, bins.Select(b => b.Code));
        Assert.Equal(5, (await StoredAsync(branch.Id)).Count);
    }

    [Fact]
    public async Task The_bin_directory_fills_in_areas_that_went_missing_before_it_answers()
    {
        // Stock (10) and Raf Sorgula (08) read areas through IBinDirectory; a location whose hook failed must not wait
        // for a restart or for someone to open its Raflar page.
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ALAN-9");
        await DeleteAreasAsync(branch.Id, BinAreas.Kinds.ToArray());

        using var scope = factory.Services.CreateScope();
        var directory = scope.ServiceProvider.GetRequiredService<IBinDirectory>();
        var incoming = await directory.FindByCodeAsync("ALAN-9", "GELENLER", Ct);
        await DeleteAreasAsync(branch.Id, BinKind.Damaged);
        var listed = await directory.ListAsync(branch.Id, [BinKind.Damaged], cancellationToken: Ct);
        var unknown = await directory.FindByCodeAsync("ALAN-9", "YOK1", Ct);

        Assert.Equal(BinKind.Incoming, incoming!.Kind);
        Assert.Equal(["HASARLI"], listed.Select(b => b.Code));
        Assert.Null(unknown);
        Assert.Equal(AreaCodes, (await StoredAsync(branch.Id)).Select(b => b.Code));
    }

    [Fact]
    public async Task Startup_fills_in_the_areas_of_every_location()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var first = await CreateBranchAsync(admin, "ALAN-5A");
        var second = await CreateBranchAsync(admin, "ALAN-5B");
        await DeleteAreasAsync(first.Id, BinAreas.Kinds.ToArray());
        await DeleteAreasAsync(second.Id, BinKind.Damaged);

        await factory.Services.InitializeInventoryModuleAsync(Ct);

        Assert.Equal(AreaCodes, (await StoredAsync(first.Id)).Select(b => b.Code));
        Assert.Equal(AreaCodes, (await StoredAsync(second.Id)).Select(b => b.Code));
    }

    [Fact]
    public async Task Two_listings_at_once_do_not_open_an_area_twice()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ALAN-6");
        await DeleteAreasAsync(branch.Id, BinAreas.Kinds.ToArray());

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => admin.GetAsync($"/api/branches/{branch.Id}/bins", Ct)));
        var statuses = responses.Select(r => r.StatusCode).ToList();
        foreach (var response in responses)
        {
            response.Dispose();
        }

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.OK, s));
        Assert.Equal(AreaCodes, (await StoredAsync(branch.Id)).Select(b => b.Code));
    }

    [Fact]
    public async Task An_area_can_be_neither_changed_nor_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "ALAN-7");
        var incoming = (await ListAsync(admin, branch.Id)).Single(b => b.Kind == BinKind.Incoming);

        using var rename = await PutBinAsync(admin, incoming.Id, "GELEN", null, true);
        using var note = await PutBinAsync(admin, incoming.Id, incoming.Code, "not", true);
        using var deactivate = await PutBinAsync(admin, incoming.Id, incoming.Code, null, false);
        using var delete = await admin.DeleteAsync($"/api/bins/{incoming.Id}", Ct);

        await BranchTests.AssertValidationAsync(rename, "kind");
        await BranchTests.AssertValidationAsync(note, "kind");
        await BranchTests.AssertValidationAsync(deactivate, "kind");
        await BranchTests.AssertValidationAsync(delete, "bin");
        Assert.Equivalent(incoming, (await ListAsync(admin, branch.Id)).Single(b => b.Kind == BinKind.Incoming), strict: true);
    }

    [Fact]
    public async Task A_location_is_created_even_when_a_hook_fails()
    {
        await using var failing = new FailingHookFactory();
        using var admin = await failing.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("KANCA-1", "Kanca", BranchType.Store), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<List<Bin>> StoredAsync(Guid branchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await BinDirectory.Ordered(db.Bins.AsNoTracking().Where(b => b.BranchId == branchId && b.Kind != BinKind.Shelf)).ToListAsync(Ct);
    }

    private async Task DeleteAreasAsync(Guid branchId, params BinKind[] kinds)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.Bins.Where(b => b.BranchId == branchId && kinds.Contains(b.Kind)).ExecuteDeleteAsync(Ct);
    }

    private sealed class FailingHookFactory : OtomasyonApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddScoped<IBranchCreatedHandler, FailingHook>());
        }
    }

    private sealed class FailingHook : IBranchCreatedHandler
    {
        public Task HandleAsync(BranchInfo branch, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("forced failure");
    }
}
