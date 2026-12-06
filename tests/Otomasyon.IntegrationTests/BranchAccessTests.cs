using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>User x location access (Görüntüle / İşlem), kept in Identity and asked for through <see cref="IBranchAccess"/>.</summary>
public sealed class BranchAccessTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_administrator_gives_a_user_view_or_operate_access_per_location()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "erisim.bir", []);
        var store = await CreateBranchAsync(admin, "ERISIM-M");
        var warehouse = await CreateBranchAsync(admin, "ERISIM-D");

        var set = await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(store.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(warehouse.Id, BranchAccessLevel.View));
        var stored = await admin.GetFromJsonAsync<List<UserBranchAccessEntry>>($"/api/users/{user.Id}/branch-access", Ct);

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal(2, stored!.Count);
        Assert.Contains(stored, e => e.BranchId == store.Id && e.Level == BranchAccessLevel.Operate);
        Assert.Contains(stored, e => e.BranchId == warehouse.Id && e.Level == BranchAccessLevel.View);
    }

    [Fact]
    public async Task Setting_access_replaces_what_was_there_and_an_empty_list_clears_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "erisim.iki", []);
        var first = await CreateBranchAsync(admin, "DEGIS-1");
        var second = await CreateBranchAsync(admin, "DEGIS-2");

        await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(first.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(second.Id, BranchAccessLevel.View));
        await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(second.Id, BranchAccessLevel.Operate));
        var replaced = await admin.GetFromJsonAsync<List<UserBranchAccessEntry>>($"/api/users/{user.Id}/branch-access", Ct);
        await SetAccessAsync(admin, user.Id);
        var cleared = await admin.GetFromJsonAsync<List<UserBranchAccessEntry>>($"/api/users/{user.Id}/branch-access", Ct);

        Assert.Equal([new UserBranchAccessEntry(second.Id, BranchAccessLevel.Operate)], replaced);
        Assert.Empty(cleared!);
    }

    [Fact]
    public async Task A_location_that_does_not_exist_is_refused_and_nothing_is_saved()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "erisim.uc", []);
        var real = await CreateBranchAsync(admin, "GERCEK-1");

        using var response = await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(real.Id, BranchAccessLevel.View), new UserBranchAccessEntry(Guid.NewGuid(), BranchAccessLevel.View));
        var stored = await admin.GetFromJsonAsync<List<UserBranchAccessEntry>>($"/api/users/{user.Id}/branch-access", Ct);

        await BranchTests.AssertValidationAsync(response, "access");
        Assert.Empty(stored!);
    }

    [Fact]
    public async Task A_location_listed_twice_and_an_unknown_level_are_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "erisim.dort", []);
        var branch = await CreateBranchAsync(admin, "IKILI-1");

        using var twice = await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(branch.Id, BranchAccessLevel.View), new UserBranchAccessEntry(branch.Id, BranchAccessLevel.Operate));
        using var level = await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(branch.Id, (BranchAccessLevel)9));

        await BranchTests.AssertValidationAsync(twice, "access");
        await BranchTests.AssertValidationAsync(level, "access");
    }

    [Fact]
    public async Task Access_for_an_unknown_user_is_not_found()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var put = await SetAccessAsync(admin, Guid.NewGuid());
        using var get = await admin.GetAsync($"/api/users/{Guid.NewGuid()}/branch-access", Ct);

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    }

    [Fact]
    public async Task Reading_access_needs_the_users_view_permission_and_changing_it_the_users_manage_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var target = await TestUsers.CreateAsync(admin, "erisim.hedef", []);
        var (_, viewer) = await factory.SignedInWithAsync(admin, "erisim.gorur", IdentityPermissions.UsersView);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "erisim.hicbir");
        using var viewerClient = viewer;
        using var nobodyClient = nobody;

        using var read = await viewer.GetAsync($"/api/users/{target.Id}/branch-access", Ct);
        using var write = await SetAccessAsync(viewer, target.Id);
        using var nobodyRead = await nobody.GetAsync($"/api/users/{target.Id}/branch-access", Ct);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nobodyRead.StatusCode);
    }

    [Fact]
    public async Task Other_modules_ask_whether_a_user_may_view_or_operate_at_a_location()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "sorulan.kisi", []);
        var operate = await CreateBranchAsync(admin, "SORU-OP");
        var view = await CreateBranchAsync(admin, "SORU-GR");
        var none = await CreateBranchAsync(admin, "SORU-YOK");
        await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(operate.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(view.Id, BranchAccessLevel.View));

        using var scope = factory.Services.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<IBranchAccess>();

        Assert.True(await access.CanViewAsync(user.Id, operate.Id, Ct));
        Assert.True(await access.CanOperateAsync(user.Id, operate.Id, Ct));
        Assert.True(await access.CanViewAsync(user.Id, view.Id, Ct));
        Assert.False(await access.CanOperateAsync(user.Id, view.Id, Ct));
        Assert.False(await access.CanViewAsync(user.Id, none.Id, Ct));
        Assert.False(await access.CanOperateAsync(user.Id, none.Id, Ct));
        Assert.False(await access.CanViewAsync(Guid.NewGuid(), operate.Id, Ct));
        Assert.False(await access.CanViewAsync(user.Id, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task An_administrator_may_operate_at_every_location_and_a_passive_user_at_none()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "YONET-1");
        var user = await TestUsers.CreateAsync(admin, "pasife.alinan", []);
        await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(branch.Id, BranchAccessLevel.Operate));
        var users = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!;
        var administrator = users.Single(u => u.UserName == OtomasyonApiFactory.AdminUserName);
        using var deactivate = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(false), Ct);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        using var scope = factory.Services.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<IBranchAccess>();

        Assert.True(await access.CanOperateAsync(administrator.Id, branch.Id, Ct));
        Assert.True(await access.CanViewAsync(administrator.Id, branch.Id, Ct));
        Assert.False(await access.CanViewAsync(administrator.Id, Guid.NewGuid(), Ct));
        Assert.False(await access.CanViewAsync(user.Id, branch.Id, Ct));
        Assert.False(await access.CanOperateAsync(user.Id, branch.Id, Ct));
    }

    [Fact]
    public async Task Other_modules_list_every_location_a_user_may_see_in_one_call()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "liste.kisi", []);
        var passive = await TestUsers.CreateAsync(admin, "liste.pasif", []);
        var operate = await CreateBranchAsync(admin, "LISTE-OP");
        var view = await CreateBranchAsync(admin, "LISTE-GR");
        await CreateBranchAsync(admin, "LISTE-YOK");
        await SetAccessAsync(admin, user.Id, new UserBranchAccessEntry(operate.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(view.Id, BranchAccessLevel.View));
        await SetAccessAsync(admin, passive.Id, new UserBranchAccessEntry(operate.Id, BranchAccessLevel.Operate));
        using var deactivate = await admin.PutAsJsonAsync($"/api/users/{passive.Id}/status", new SetUserStatusRequest(false), Ct);
        var users = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!;
        var administrator = users.Single(u => u.UserName == OtomasyonApiFactory.AdminUserName);
        var branches = (await admin.GetFromJsonAsync<List<BranchInfo>>("/api/branches", Ct))!;

        using var scope = factory.Services.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<IBranchAccess>();
        var listed = await access.ListAsync(user.Id, Ct);
        var all = await access.ListAsync(administrator.Id, Ct);

        Assert.Equal(
            [new UserBranchAccessEntry(operate.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(view.Id, BranchAccessLevel.View)],
            listed.OrderBy(e => e.Level == BranchAccessLevel.View));
        Assert.Equal(branches.Select(b => b.Id).Order(), all.Select(e => e.BranchId).Order());
        Assert.All(all, e => Assert.Equal(BranchAccessLevel.Operate, e.Level));
        Assert.Empty(await access.ListAsync(passive.Id, Ct));
        Assert.Empty(await access.ListAsync(Guid.NewGuid(), Ct));
    }

    private static Task<HttpResponseMessage> SetAccessAsync(HttpClient client, Guid userId, params UserBranchAccessEntry[] access) =>
        client.PutAsJsonAsync($"/api/users/{userId}/branch-access", new SetUserBranchAccessRequest(access), Ct);

    private static async Task<BranchInfo> CreateBranchAsync(HttpClient admin, string code)
    {
        using var response = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest(code, code, BranchType.Warehouse), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BranchInfo>(Ct))!;
    }
}
