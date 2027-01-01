using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>The live signals of the real hub in the tabs of the desktop app (ADR 0036): one connection for the person, and only the tab that is seen hears it.</summary>
public sealed class DesktopAppLiveTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    [Fact]
    public async Task Three_tabs_have_one_connection_and_a_hidden_one_reads_once_when_it_is_shown()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "canli.sekmeler", [InventoryPermissions.StockView]);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            var workspace = await app.SignInNewAsync(admin, user.UserName);
            var (first, second, third) = (DesktopApp.Open(workspace, "/a"), DesktopApp.Open(workspace, "/b"), DesktopApp.Open(workspace, "/c"));
            Assert.Equal(1, app.ConnectionsOf(user.Id));

            factory.Publish(Stock());
            await app.UntilAsync(() => third.Signals == 1);
            // Each signal is handed to all tabs at once, so what the hidden ones have not heard by now they will not hear.
            Assert.Equal((0, 0), (first.Signals + first.Reads, second.Signals + second.Reads));

            workspace.Tabs.Activate(workspace.Tabs.All[1]);
            Assert.Equal((0, 1), (first.Signals, first.Reads));
            workspace.Tabs.Activate(workspace.Tabs.All[3]);
            workspace.Tabs.Activate(workspace.Tabs.All[1]);
            Assert.Equal((1, 1), (first.Reads, third.Signals + third.Reads));

            factory.Publish(Stock());
            await app.UntilAsync(() => first.Signals == 1);
            Assert.Equal((0, 1), (second.Signals + second.Reads, third.Signals + third.Reads));
            Assert.Equal(1, app.ConnectionsOf(user.Id));
        });
    }

    [Fact]
    public async Task A_locked_workspace_has_no_connection_and_its_tabs_read_once_when_it_is_open_again()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "canli.kilitli", [InventoryPermissions.StockView]);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            var workspace = await app.SignInNewAsync(admin, user.UserName);
            var (behind, front) = (DesktopApp.Open(workspace, "/a"), DesktopApp.Open(workspace, "/b"));

            app.Workspaces.SwitchUser();
            await app.UntilAsync(() => app.ConnectionsOf(user.Id) == 0);
            factory.Publish(Stock());
            await app.SignInAsync(user.UserName);

            Assert.Equal(1, app.ConnectionsOf(user.Id));
            Assert.Equal((0, 1), (front.Signals, front.Reads));
            Assert.Equal(0, behind.Signals + behind.Reads);
            workspace.Tabs.Activate(workspace.Tabs.All[1]);
            Assert.Equal((0, 1), (behind.Signals, behind.Reads));
        });
    }

    private static LiveSignal Stock() => new(LiveTopic.Stock, [Guid.NewGuid()], [], []);
}
