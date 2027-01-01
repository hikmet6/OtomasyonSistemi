using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>A connection's view is read again soon, so a test sees within seconds what ends it.</summary>
public sealed class QuickSweepHubApiFactory : LiveHubApiFactory
{
    protected override IEnumerable<(string Key, string Value)> Settings => [("Live:AccessCacheSeconds", "0"), ("Live:SweepSeconds", "1")];
}

/// <summary>The live hub with a session of the desktop app: the same policy as a browser's, and the token only in the header.</summary>
public sealed class DesktopLiveHubTests(QuickSweepHubApiFactory factory) : IClassFixture<QuickSweepHubApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task The_app_connects_and_receives_what_its_channel_may_see(HttpTransportType transport)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, $"canli.{transport}", []);
        await LiveDevices.SetGrantsAsync(
            admin, user.Id, LiveDevices.Grant(IdentityPermissions.Login), LiveDevices.Grant(IdentityPermissions.DevicesView, Channels.DesktopApp));
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);

        await using var listener = await LiveListener.ConnectAsync(factory, app, transport);
        await listener.WaitForNewAsync(
            s => s.Topic == LiveTopic.Devices,
            () =>
            {
                factory.Publish(LiveSignal.Everything(LiveTopic.Devices));
                return Task.CompletedTask;
            });

        app.Dispose();
    }

    [Fact]
    public async Task Without_a_good_token_the_hub_answers_401()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "canli.cikmis", []);
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        var token = app.AccessToken;
        using (await app.LogoutAsync())
        {
        }

        foreach (var bad in new[] { null, "bozuk", token })
        {
            app.AccessToken = bad;
            await using var listener = LiveListener.Create(factory, app);
            var refused = await Assert.ThrowsAsync<HttpRequestException>(() => listener.Connection.StartAsync(Ct));
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        app.Dispose();
    }

    /// <summary>A connection left over does not outlive its session by more than the view of it is kept; another session's goes on.</summary>
    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task A_connection_is_cut_soon_after_its_session_was_closed(HttpTransportType transport)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, $"canli.kalan.{transport}", []);
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        var first = app.AccessToken;
        await using var left = await LiveListener.ConnectAsync(factory, app, transport);
        using (var login = await app.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        await using var stays = await LiveListener.ConnectAsync(factory, app, transport);
        app.AccessToken = first;
        using (await app.LogoutAsync())
        {
        }

        await left.AssertCutAsync();
        Assert.False(stays.Closed.IsCompleted);
        app.Dispose();
    }

    /// <summary>Nobody closed the session, its hours are over: a connection opened in time does not outlive it either.</summary>
    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task A_connection_is_cut_soon_after_its_session_ran_out(HttpTransportType transport)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, $"canli.dolan.{transport}", []);
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        await using var listener = await LiveListener.ConnectAsync(factory, app, transport);
        await Task.Delay(LiveListener.Settle, Ct); // the request that holds the connection is with the server

        await DesktopDevices.SqlAsync(
            factory, $"UPDATE [identity].[DesktopSessions] SET [ExpiresAt] = DATEADD(second, -1, SYSUTCDATETIME()) WHERE [UserId] = '{user.Id}'");

        await listener.AssertCutAsync();
        Assert.Equal(1, await DesktopDevices.SessionsOfAsync(factory, user.Id)); // it ran out, and nobody has cleared it away
        app.Dispose();
    }

    [Fact]
    public async Task Revoking_the_device_cuts_the_connection()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "canli.iptal", []);
        var (app, deviceId) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        await using var listener = await LiveListener.ConnectAsync(factory, app);

        await LiveDevices.RevokeAsync(admin, deviceId);

        await listener.AssertCutAsync();
        app.Dispose();
    }
}
