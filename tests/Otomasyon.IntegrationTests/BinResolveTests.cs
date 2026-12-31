using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Opening the bin a label names (B:&lt;location&gt;:&lt;bin&gt;), and the bin directory other modules read.</summary>
public sealed class BinResolveTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_label_in_any_case_opens_its_bin()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "COZ-1");
        var bin = await CreateBinAsync(admin, branch.Id, "AB01");

        var resolved = await admin.GetFromJsonAsync<BinInfo>("/api/bins/resolve?label=b:coz-1:ab01", Ct);
        var area = await admin.GetFromJsonAsync<BinInfo>("/api/bins/resolve?label=B:COZ-1:GELENLER", Ct);

        Assert.Equivalent(bin, resolved, strict: true);
        Assert.Equal(BinKind.Incoming, area!.Kind);
    }

    [Fact]
    public async Task An_unknown_bin_or_location_is_not_found_and_text_that_is_not_a_label_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "COZ-2");

        using var noBin = await admin.GetAsync("/api/bins/resolve?label=B:COZ-2:YOK99", Ct);
        using var noBranch = await admin.GetAsync("/api/bins/resolve?label=B:YOKLOK:AB01", Ct);
        using var bare = await admin.GetAsync("/api/bins/resolve?label=AB01", Ct);
        using var empty = await admin.GetAsync("/api/bins/resolve", Ct);

        Assert.Equal(HttpStatusCode.NotFound, noBin.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noBranch.StatusCode);
        await BranchTests.AssertValidationAsync(bare, "label");
        await BranchTests.AssertValidationAsync(empty, "label");
    }

    [Fact]
    public async Task An_inactive_bin_still_resolves_and_says_so()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "COZ-3");
        var bin = await CreateBinAsync(admin, branch.Id, "P1");
        using var deactivate = await PutBinAsync(admin, bin.Id, "P1", null, false);

        var resolved = await admin.GetFromJsonAsync<BinInfo>("/api/bins/resolve?label=B:COZ-3:P1", Ct);

        Assert.False(resolved!.IsActive);
    }

    [Fact]
    public async Task A_label_of_a_location_closed_to_the_caller_is_forbidden()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var open = await CreateBranchAsync(admin, "COZ-4A");
        var closed = await CreateBranchAsync(admin, "COZ-4B");
        await CreateBinAsync(admin, closed.Id, "K1");
        var (_, user) = await UserAsync(factory, admin, "coz.kisi", [InventoryPermissions.BinsView],
            new UserBranchAccessEntry(open.Id, BranchAccessLevel.View));
        using var userClient = user;

        using var response = await user.GetAsync("/api/bins/resolve?label=B:COZ-4B:K1", Ct);
        using var missing = await user.GetAsync("/api/bins/resolve?label=B:COZ-4B:YOK1", Ct);

        // The same answer whether or not the bin exists there, so codes cannot be tried out at a closed location.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
    }

    [Fact]
    public async Task The_directory_finds_bins_by_code_and_lists_them_by_kind_and_state()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "COZ-5", hasReservedArea: true);
        await CreateBinAsync(admin, branch.Id, "A10");
        await CreateBinAsync(admin, branch.Id, "A2");
        var passive = await CreateBinAsync(admin, branch.Id, "A1");
        using var deactivate = await PutBinAsync(admin, passive.Id, "A1", null, false);

        using var scope = factory.Services.CreateScope();
        var directory = scope.ServiceProvider.GetRequiredService<IBinDirectory>();
        var found = await directory.FindByCodeAsync("coz-5", "a10", Ct);
        var missing = await directory.FindByCodeAsync("COZ-5", "A99", Ct);
        var shelves = await directory.ListAsync(branch.Id, [BinKind.Shelf], includeInactive: false, Ct);
        var all = await directory.ListAsync(branch.Id, cancellationToken: Ct);

        Assert.Equal("A10", found!.Code);
        Assert.Null(missing);
        Assert.Equal(["A2", "A10"], shelves.Select(b => b.Code));
        Assert.Equal(8, all.Count);
        Assert.True(all.Single(b => b.Kind == BinKind.Reserved).Enabled);
        Assert.Equivalent(found, await directory.FindAsync(found.Id, Ct), strict: true);
    }
}
