using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Deactivating and deleting bins against their stock (issue 09: a bin with stock cannot be deactivated).</summary>
public sealed class BinActivationTests(BinUsageApiFactory factory) : IClassFixture<BinUsageApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bin_with_stock_can_be_neither_deactivated_nor_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "STOK-1");
        var bin = await CreateBinAsync(admin, branch.Id, "S1");
        factory.Usage.WithStock[bin.Id] = true;

        using var deactivate = await PutBinAsync(admin, bin.Id, "S1", null, false);
        using var delete = await admin.DeleteAsync($"/api/bins/{bin.Id}", Ct);

        await BranchTests.AssertValidationAsync(deactivate, "isActive");
        Assert.Contains("Rafta stok var", await deactivate.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await BranchTests.AssertValidationAsync(delete, "bin");
        Assert.True((await admin.GetFromJsonAsync<BinInfo>($"/api/bins/{bin.Id}", Ct))!.IsActive);
    }

    [Fact]
    public async Task A_bin_with_history_but_no_stock_is_deactivated_but_not_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "STOK-2");
        var bin = await CreateBinAsync(admin, branch.Id, "S1");
        factory.Usage.WithMovements[bin.Id] = true;

        using var delete = await admin.DeleteAsync($"/api/bins/{bin.Id}", Ct);
        using var deactivate = await PutBinAsync(admin, bin.Id, "S1", null, false);

        await BranchTests.AssertValidationAsync(delete, "bin");
        Assert.Contains("stok geçmişi var", await delete.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.False((await deactivate.Content.ReadFromJsonAsync<BinInfo>(Ct))!.IsActive);
    }

    [Fact]
    public async Task An_inactive_bin_keeps_its_code_and_can_be_activated_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "STOK-3");
        var bin = await CreateBinAsync(admin, branch.Id, "P1");

        using var deactivate = await PutBinAsync(admin, bin.Id, "P1", null, false);
        using var reopen = await PostBinAsync(admin, branch.Id, "P1");
        var listed = (await ListAsync(admin, branch.Id)).Single(b => b.Id == bin.Id);
        using var activate = await PutBinAsync(admin, bin.Id, "P1", null, true);

        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        await BranchTests.AssertValidationAsync(reopen, "code");
        Assert.False(listed.IsActive);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
        Assert.True((await activate.Content.ReadFromJsonAsync<BinInfo>(Ct))!.IsActive);
    }

    [Fact]
    public async Task A_bin_without_stock_or_history_is_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "STOK-4");
        var bin = await CreateBinAsync(admin, branch.Id, "S1");

        using var delete = await admin.DeleteAsync($"/api/bins/{bin.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }

    [Fact]
    public async Task Deleting_a_bin_someone_else_deleted_meanwhile_is_not_an_error()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "YARIS-1");
        var bin = await CreateBinAsync(admin, branch.Id, "Y1");
        factory.Usage.WhileChecking[bin.Id] = async () => (await admin.DeleteAsync($"/api/bins/{bin.Id}", Ct)).Dispose();

        using var delete = await admin.DeleteAsync($"/api/bins/{bin.Id}", Ct);
        using var after = await admin.GetAsync($"/api/bins/{bin.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    [Fact]
    public async Task Changing_a_bin_someone_else_deleted_meanwhile_is_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "YARIS-2");
        var bin = await CreateBinAsync(admin, branch.Id, "Y2");
        factory.Usage.WhileChecking[bin.Id] = async () => (await admin.DeleteAsync($"/api/bins/{bin.Id}", Ct)).Dispose();

        using var deactivate = await PutBinAsync(admin, bin.Id, "Y2", null, false);

        Assert.Equal(HttpStatusCode.NotFound, deactivate.StatusCode);
    }
}
