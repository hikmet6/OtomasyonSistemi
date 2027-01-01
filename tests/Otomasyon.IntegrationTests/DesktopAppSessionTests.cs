using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.IntegrationTests;

/// <summary>What becomes of a person's workspace when its session ends, is replaced or is closed on the real server, and of two people's beside each other.</summary>
public sealed class DesktopAppSessionTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    private const string NewPassword = "Baska-sifre-1";

    /// <summary>What everybody may ask for. Not their own name: what a call under /api/auth is answered says nothing of the session (SessionExpiryHandler).</summary>
    private const string Anything = "/api/me/favorites";

    [Fact]
    public async Task A_password_reset_locks_the_workspace_once_and_the_new_password_opens_it_as_it_was()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "oturum.sifirlanan", []);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            var workspace = await app.SignInNewAsync(admin, user.UserName);
            var (behind, front) = (DesktopApp.Open(workspace, "/stok-durumu?urun=5"), DesktopApp.Open(workspace, "/siparisler/yeni"));
            var tabs = workspace.Tabs.All.ToArray();
            List<LockReason?> locks = [];
            workspace.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(workspace.Locked))
                {
                    locks.Add(workspace.Locked);
                }
            };
            var old = app.SessionOf(user.Id);

            await ResetAsync(admin, user.Id);
            await Task.WhenAll(Enumerable.Range(0, 10).Select(i => DesktopApp.AskAsync(i % 2 == 0 ? front : behind, Anything)));
            await app.UntilAsync(() => workspace.Locked is not null && app.ConnectionsOf(user.Id) == 0);
            await app.IdleAsync();

            Assert.Equal([LockReason.SessionEnded], locks);
            Assert.Same(workspace, app.Workspaces.Front);
            Assert.True(await app.HasAsync(old)); // refused, and nobody has cleared it away
            Assert.Equal(LoginOutcome.InvalidCredentials, (await app.Workspaces.SignInAsync(user.UserName, TestUsers.Password)).Refusal);

            Assert.Same(workspace, await app.SignInAsync(user.UserName, NewPassword));

            Assert.Equal([LockReason.SessionEnded, null], locks);
            Assert.Equal(tabs, workspace.Tabs.All);
            Assert.Equal(["/", "/stok-durumu?urun=5", "/siparisler/yeni"], tabs.Select(tab => tab.Address));
            Assert.Empty(front.SentTo);
            Assert.Equal(HttpStatusCode.OK, await DesktopApp.AskAsync(front, Anything));
            await app.UntilAsync(async () => !await app.HasAsync(old));
            Assert.True(await app.HasAsync(app.SessionOf(user.Id)));
        });
    }

    [Fact]
    public async Task A_session_that_an_administrator_ends_locks_the_workspace_though_nobody_asks_the_server_anything()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "oturum.kapanan", []);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            var workspace = await app.SignInNewAsync(admin, user.UserName);

            await ResetAsync(admin, user.Id);

            await app.UntilAsync(() => workspace.Locked == LockReason.SessionEnded);
        });
    }

    [Fact]
    public async Task A_refusal_that_comes_late_for_the_old_token_changes_nothing()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "oturum.geciken", []);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            var workspace = await app.SignInNewAsync(admin, user.UserName);
            var page = DesktopApp.Open(workspace, "/stok-durumu");
            var old = app.SessionOf(user.Id);
            var onTheWay = app.Way.Hold(Anything);
            var late = DesktopApp.AskAsync(page, Anything);

            await app.SignInAsync(user.UserName);
            await app.UntilAsync(async () => !await app.HasAsync(old));
            onTheWay.SetResult();

            Assert.Equal(HttpStatusCode.Unauthorized, await late);
            await app.IdleAsync();
            Assert.Null(workspace.Locked);
            Assert.Equal(HttpStatusCode.OK, await DesktopApp.AskAsync(page, Anything));
        });
    }

    [Fact]
    public async Task Two_people_at_one_computer_each_have_only_what_is_theirs()
    {
        var admin = await factory.AdministratorAsync();
        var first = await TestUsers.CreateAsync(admin.Http, "iki.birinci", [IdentityPermissions.UsersView]);
        var second = await TestUsers.CreateAsync(admin.Http, "iki.ikinci", [InventoryPermissions.StockView]);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            var firsts = await app.SignInNewAsync(admin, first.UserName);
            var ofFirst = DesktopApp.Open(firsts, "/kullanicilar");
            Assert.Null(await ofFirst.Services.GetRequiredService<FavoritesState>().ToggleAsync(ScreenCatalog.All[0]));

            var seconds = await app.SignInAsync(second.UserName);
            var ofSecond = DesktopApp.Open(seconds, "/stok-durumu");

            // The first one's page works on behind the lock, in the name of its own person.
            Assert.Equal((first.Id, second.Id), (await WhoAsync(ofFirst), await WhoAsync(ofSecond)));
            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Forbidden), (await DesktopApp.AskAsync(ofFirst, "/api/users"), await DesktopApp.AskAsync(ofSecond, "/api/users")));
            Assert.Equal(
                (HttpStatusCode.Forbidden, HttpStatusCode.OK),
                (await DesktopApp.AskAsync(ofFirst, "/api/stock/branches"), await DesktopApp.AskAsync(ofSecond, "/api/stock/branches")));
            await app.IdleAsync();
            Assert.Equal((LockReason.Switched, null), (firsts.Locked, seconds.Locked));

            await ofSecond.Services.GetRequiredService<FavoritesState>().EnsureLoadedAsync(second.UserName);
            Assert.Empty(ofSecond.Services.GetRequiredService<FavoritesState>().Items);
            Assert.Single(ofFirst.Services.GetRequiredService<FavoritesState>().Items);
            Assert.Equal((1, 1), (await DesktopDevices.SessionsOfAsync(factory, first.Id), await DesktopDevices.SessionsOfAsync(factory, second.Id)));
        });
    }

    [Fact]
    public async Task Signing_out_deletes_the_session_on_the_server_and_ends_its_connection_and_nobody_elses()
    {
        var admin = await factory.AdministratorAsync();
        var leaves = await TestUsers.CreateAsync(admin.Http, "cikis.giden", []);
        var stays = await TestUsers.CreateAsync(admin.Http, "cikis.kalan", []);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            await app.SignInNewAsync(admin, stays.UserName);
            await app.SignInAsync(leaves.UserName);
            Assert.Equal(1, app.ConnectionsOf(leaves.Id));

            Assert.True(await app.Workspaces.SignOutAsync());

            Assert.Equal((0, 1), (await DesktopDevices.SessionsOfAsync(factory, leaves.Id), await DesktopDevices.SessionsOfAsync(factory, stays.Id)));
            await app.UntilAsync(() => app.ConnectionsOf(leaves.Id) == 0);

            await app.Workspaces.CloseAllAsync();
            Assert.Equal(0, await DesktopDevices.SessionsOfAsync(factory, stays.Id));
        });
    }

    private static async Task<Guid> WhoAsync(FakePage page) => (await DesktopApp.ReadAsync<CurrentUserResponse>(page, "/api/auth/me")).Id;

    private static async Task ResetAsync(BrowserClient admin, Guid userId)
    {
        using var reset = await admin.PostAsJsonAsync($"/api/users/{userId}/password", new ResetPasswordRequest(NewPassword));
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
    }
}
