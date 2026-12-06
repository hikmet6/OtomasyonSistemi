using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Who may see and change bins: the permission, and the user's access to the bin's location.</summary>
public sealed class BinPermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Viewing_needs_the_view_permission_and_access_to_the_location()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var seen = await CreateBranchAsync(admin, "YETKI-G");
        var hidden = await CreateBranchAsync(admin, "YETKI-H");
        var seenBin = await CreateBinAsync(admin, seen.Id, "G1");
        var hiddenBin = await CreateBinAsync(admin, hidden.Id, "H1");
        var (_, viewer) = await UserAsync(factory, admin, "raf.gorur", [InventoryPermissions.BinsView],
            new UserBranchAccessEntry(seen.Id, BranchAccessLevel.View));
        var (_, nobody) = await UserAsync(factory, admin, "raf.izinsiz", [],
            new UserBranchAccessEntry(seen.Id, BranchAccessLevel.Operate));
        using var viewerClient = viewer;
        using var nobodyClient = nobody;

        using var list = await viewer.GetAsync($"/api/branches/{seen.Id}/bins", Ct);
        using var get = await viewer.GetAsync($"/api/bins/{seenBin.Id}", Ct);
        using var hiddenList = await viewer.GetAsync($"/api/branches/{hidden.Id}/bins", Ct);
        using var hiddenGet = await viewer.GetAsync($"/api/bins/{hiddenBin.Id}", Ct);
        using var noPermission = await nobody.GetAsync($"/api/branches/{seen.Id}/bins", Ct);

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, hiddenList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, hiddenGet.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noPermission.StatusCode);
    }

    [Fact]
    public async Task Changing_needs_the_manage_permission_and_operate_access_to_the_location()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var operate = await CreateBranchAsync(admin, "YETKI-I");
        var view = await CreateBranchAsync(admin, "YETKI-V");
        var viewBin = await CreateBinAsync(admin, view.Id, "V1");
        var (_, manager) = await UserAsync(factory, admin, "raf.yonetir", [InventoryPermissions.BinsView, InventoryPermissions.BinsManage],
            new UserBranchAccessEntry(operate.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(view.Id, BranchAccessLevel.View));
        var (_, viewer) = await UserAsync(factory, admin, "raf.sadecegorur", [InventoryPermissions.BinsView],
            new UserBranchAccessEntry(operate.Id, BranchAccessLevel.Operate));
        using var managerClient = manager;
        using var viewerClient = viewer;

        using var created = await PostBinAsync(manager, operate.Id, "I1");
        using var viewOnly = await PostBinAsync(manager, view.Id, "V2");
        using var viewOnlyPut = await PutBinAsync(manager, viewBin.Id, "V9", null, true);
        using var viewOnlyDelete = await manager.DeleteAsync($"/api/bins/{viewBin.Id}", Ct);
        using var withoutManage = await PostBinAsync(viewer, operate.Id, "I2");
        using var viewOnlyBatch = await manager.PostAsJsonAsync($"/api/branches/{view.Id}/bins/batch", new BinBatchRequest(["V3"]), Ct);
        using var batchWithoutManage = await viewer.PostAsJsonAsync($"/api/branches/{operate.Id}/bins/batch", new BinBatchRequest(["I3"]), Ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewOnly.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewOnlyPut.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewOnlyDelete.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, withoutManage.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewOnlyBatch.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, batchWithoutManage.StatusCode);
    }

    [Fact]
    public async Task A_permission_granted_only_on_the_phone_does_not_work_from_a_computer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "YETKI-T");
        var (user, client) = await UserAsync(factory, admin, "raf.telefon", [],
            new UserBranchAccessEntry(branch.Id, BranchAccessLevel.Operate));
        using var userClient = client;
        using var grant = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
             new(InventoryPermissions.BinsView, Channels.Phone, UserPermissionEffect.Grant)]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);

        using var computer = await client.GetAsync($"/api/branches/{branch.Id}/bins", Ct);
        using var phoneRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/branches/{branch.Id}/bins");
        phoneRequest.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
        using var phone = await client.SendAsync(phoneRequest, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, computer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, phone.StatusCode);
    }
}
