using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The live hub over the real test server (issue 17, K4, K5, K7): it opens only with the session, an approved device and the
/// login permission, takes no calls from clients, and sends each signal only to the connections whose channel holds the
/// topic's permission and whose user sees one of its locations.
/// </summary>
public sealed class LiveHubAuthorizationTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_session_the_hub_answers_401()
    {
        using var stranger = new BrowserClient(factory);
        await using var listener = LiveListener.Create(factory, stranger);

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => listener.Connection.StartAsync(Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task A_session_without_a_genuine_approved_device_gets_403()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(admin, "hub.cihazsiz");
        await LiveDevices.CreateUserAsync(admin, "hub.bekleyen");
        var (browser, deviceId) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.cihazsiz");
        using var waiting = new BrowserClient(factory);
        using var pendingLogin = await waiting.LoginAsync("hub.bekleyen", LiveDevices.Password);
        var genuine = browser.Cookie(BrowserClient.DeviceCookie)!;

        browser.SetCookie(BrowserClient.DeviceCookie, null);
        var none = await RefusalAsync(browser);
        browser.SetCookie(BrowserClient.DeviceCookie, genuine[..^4] + "AAAA");
        var forged = await RefusalAsync(browser);
        browser.SetCookie(BrowserClient.DeviceCookie, waiting.Cookie(BrowserClient.DeviceCookie));
        var pending = await RefusalAsync(browser);
        browser.SetCookie(BrowserClient.DeviceCookie, genuine);
        await LiveDevices.RevokeAsync(admin, deviceId);
        var revoked = await RefusalAsync(browser);

        Assert.Equal([HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden], [none, forged, pending, revoked]);
        browser.Dispose();
    }

    [Fact]
    public async Task An_approved_device_with_the_login_permission_connects_by_websocket_or_long_polling()
    {
        var admin = await factory.AdministratorAsync();

        await using var socket = await LiveListener.ConnectAsync(factory, admin);
        await using var polling = await LiveListener.ConnectAsync(factory, admin, HttpTransportType.LongPolling);

        Assert.Equal(HubConnectionStateConnected, socket.Connection.State.ToString());
        Assert.Equal(HubConnectionStateConnected, polling.Connection.State.ToString());
    }

    [Fact]
    public async Task A_client_cannot_call_anything_on_the_hub()
    {
        var admin = await factory.AdministratorAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() => listener.Connection.InvokeAsync("Publish", Ct));
        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() => listener.Connection.InvokeAsync("OnConnectedAsync", Ct));
    }

    [Fact]
    public async Task Negotiation_is_never_cached()
    {
        var admin = await factory.AdministratorAsync();

        using var negotiate = await admin.SendAsync(new HttpRequestMessage(HttpMethod.Post, LiveWire.Path + "/negotiate?negotiateVersion=1"));

        Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);
        var cacheControl = negotiate.Headers.CacheControl;
        Assert.NotNull(cacheControl);
        Assert.True(cacheControl.NoStore || cacheControl.NoCache, $"Cache-Control: {cacheControl}");
    }

    [Fact]
    public async Task A_user_without_the_stock_view_gets_no_stock_signal_while_one_with_it_does()
    {
        var admin = await factory.AdministratorAsync();
        var branch = await InventoryTestData.CreateBranchAsync(admin.Http, Code());
        var seer = await LiveDevices.CreateUserAsync(admin, "hub.stokgoren", LiveDevices.Grant(InventoryPermissions.StockView));
        var blind = await LiveDevices.CreateUserAsync(admin, "hub.stokgormez", LiveDevices.Grant(InventoryPermissions.ReservationsView));
        await LiveDevices.SetBranchesAsync(admin, seer.Id, branch.Id);
        await LiveDevices.SetBranchesAsync(admin, blind.Id, branch.Id);
        var (seerBrowser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.stokgoren");
        var (blindBrowser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.stokgormez");
        await using var seeing = await LiveListener.ConnectAsync(factory, seerBrowser);
        await using var notSeeing = await LiveListener.ConnectAsync(factory, blindBrowser);
        var product = Guid.NewGuid();

        factory.Publish(new LiveSignal(LiveTopic.Stock, [product], [], [branch.Id]));

        await seeing.WaitForAsync(s => s.TouchesProduct(product));
        await notSeeing.AssertNoneAsync(s => s.Topic == LiveTopic.Stock);
        seerBrowser.Dispose();
        blindBrowser.Dispose();
    }

    [Fact]
    public async Task Topics_do_not_mix_a_reservation_viewer_gets_no_count_signal()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(admin, "hub.ayirma", LiveDevices.Grant(InventoryPermissions.ReservationsView));
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.ayirma");
        await using var listener = await LiveListener.ConnectAsync(factory, browser);
        Guid count = Guid.NewGuid(), reservation = Guid.NewGuid();

        factory.Publish(new LiveSignal(LiveTopic.Counts, [], [], [], count));
        factory.Publish(new LiveSignal(LiveTopic.Reservations, [], [], [], reservation));

        await listener.WaitForAsync(s => s.Topic == LiveTopic.Reservations && s.DocumentId == reservation);
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Counts);
        browser.Dispose();
    }

    [Fact]
    public async Task The_permission_counts_on_the_connections_channel_a_computer_only_grant_does_not_reach_a_phone()
    {
        var admin = await factory.AdministratorAsync();
        var branch = await InventoryTestData.CreateBranchAsync(admin.Http, Code());
        var user = await LiveDevices.CreateUserAsync(admin, "hub.kanal", LiveDevices.Grant(InventoryPermissions.StockView, Channels.Computer));
        await LiveDevices.SetBranchesAsync(admin, user.Id, branch.Id);
        var (phone, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.kanal", Channels.Phone);
        var (computer, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.kanal", Channels.Computer);
        await using var onPhone = await LiveListener.ConnectAsync(factory, phone);
        await using var onComputer = await LiveListener.ConnectAsync(factory, computer);

        factory.Publish(new LiveSignal(LiveTopic.Stock, [Guid.NewGuid()], [], [branch.Id]));

        await onComputer.WaitForAsync(s => s.Topic == LiveTopic.Stock);
        await onPhone.AssertNoneAsync(s => s.Topic == LiveTopic.Stock);
        phone.Dispose();
        computer.Dispose();
    }

    [Fact]
    public async Task A_stock_signal_of_a_location_the_user_does_not_see_does_not_reach_them()
    {
        var admin = await factory.AdministratorAsync();
        var depo = await InventoryTestData.CreateBranchAsync(admin.Http, Code());
        var magaza = await InventoryTestData.CreateBranchAsync(admin.Http, Code());
        var user = await LiveDevices.CreateUserAsync(admin, "hub.lokasyon", LiveDevices.Grant(InventoryPermissions.StockView));
        await LiveDevices.SetBranchesAsync(admin, user.Id, depo.Id);
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.lokasyon");
        await using var listener = await LiveListener.ConnectAsync(factory, browser);
        await using var everywhere = await LiveListener.ConnectAsync(factory, admin);
        Guid atMagaza = Guid.NewGuid(), atDepo = Guid.NewGuid();

        // One signal at a time: two merged would carry both locations, and K7 sends a merged signal to both (review 17
        // engine M-5). The administrator sees every location, so the Mağaza signal has gone once it reaches them.
        factory.Publish(new LiveSignal(LiveTopic.Stock, [atMagaza], [], [magaza.Id]));
        await everywhere.WaitForAsync(s => s.TouchesProduct(atMagaza));
        await listener.AssertNoneAsync(s => s.TouchesProduct(atMagaza));
        factory.Publish(new LiveSignal(LiveTopic.Stock, [atDepo], [], [depo.Id]));

        await listener.WaitForAsync(s => s.TouchesProduct(atDepo));
        browser.Dispose();
    }

    [Fact]
    public async Task A_message_carries_ids_and_nothing_else()
    {
        var admin = await factory.AdministratorAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var product = Guid.NewGuid();

        factory.Publish(new LiveSignal(LiveTopic.Stock, [product], [Guid.NewGuid()], [], Guid.NewGuid()));
        await listener.WaitForAsync(s => s.TouchesProduct(product));

        var json = listener.Raw.Single(r => r.GetProperty("productIds").EnumerateArray().Any(p => p.GetGuid() == product));
        Assert.Equal(
            ["binIds", "branchIds", "documentId", "productIds", "topic", "wide"],
            json.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1, json.GetProperty("topic").GetInt32());
    }

    [Fact]
    public async Task Access_signals_never_reach_a_client()
    {
        var admin = await factory.AdministratorAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        factory.Publish(LiveSignal.Everything(LiveTopic.Access));
        factory.Publish(LiveSignal.Everything(LiveTopic.Devices));

        await listener.WaitForAsync(s => s.Topic == LiveTopic.Devices);
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Access);
    }

    [Fact]
    public async Task Revoking_the_device_cuts_its_open_connection_within_a_second_or_two()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(admin, "hub.kesilen");
        var (browser, deviceId) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.kesilen");
        await using var listener = await LiveListener.ConnectAsync(factory, browser);

        await LiveDevices.RevokeAsync(admin, deviceId);

        await listener.AssertCutAsync(TimeSpan.FromSeconds(2));
        browser.Dispose();
    }

    [Fact]
    public async Task Deactivating_the_user_resetting_the_password_or_taking_the_login_permission_cuts_the_connection()
    {
        var admin = await factory.AdministratorAsync();
        var passive = await LiveDevices.CreateUserAsync(admin, "hub.pasif");
        var reset = await LiveDevices.CreateUserAsync(admin, "hub.sifirlanan");
        var noLogin = await LiveDevices.CreateUserAsync(admin, "hub.girissiz");
        var (passiveBrowser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.pasif");
        var (resetBrowser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.sifirlanan");
        var (noLoginBrowser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.girissiz");
        await using var passiveListener = await LiveListener.ConnectAsync(factory, passiveBrowser);
        await using var resetListener = await LiveListener.ConnectAsync(factory, resetBrowser);
        await using var noLoginListener = await LiveListener.ConnectAsync(factory, noLoginBrowser);

        using (var status = await admin.PutAsJsonAsync($"/api/users/{passive.Id}/status", new SetUserStatusRequest(false)))
        {
            Assert.True(status.IsSuccessStatusCode);
        }

        await passiveListener.AssertCutAsync(TimeSpan.FromSeconds(2));
        using (var password = await admin.PostAsJsonAsync($"/api/users/{reset.Id}/password", new ResetPasswordRequest("Yeni-sifre-12")))
        {
            Assert.True(password.IsSuccessStatusCode);
        }

        await resetListener.AssertCutAsync(TimeSpan.FromSeconds(2));
        await LiveDevices.SetGrantsAsync(admin, noLogin.Id);
        await noLoginListener.AssertCutAsync(TimeSpan.FromSeconds(2));
        passiveBrowser.Dispose();
        resetBrowser.Dispose();
        noLoginBrowser.Dispose();
    }

    [Fact]
    public async Task Losing_the_stock_view_keeps_the_connection_but_stops_stock_signals_until_it_is_given_back()
    {
        var admin = await factory.AdministratorAsync();
        var user = await LiveDevices.CreateUserAsync(admin, "hub.stokalinan", LiveDevices.Grant(InventoryPermissions.StockView));
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "hub.stokalinan");
        await using var listener = await LiveListener.ConnectAsync(factory, browser);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid(), third = Guid.NewGuid();

        factory.Publish(new LiveSignal(LiveTopic.Stock, [first], [], []));
        await listener.WaitForAsync(s => s.TouchesProduct(first));
        await LiveDevices.SetGrantsAsync(admin, user.Id, LiveDevices.Grant(IdentityPermissions.Login));
        await Task.Delay(300, Ct);
        factory.Publish(new LiveSignal(LiveTopic.Stock, [second], [], []));
        await listener.AssertNoneAsync(s => s.TouchesProduct(second));
        await LiveDevices.SetGrantsAsync(admin, user.Id, LiveDevices.Grant(IdentityPermissions.Login), LiveDevices.Grant(InventoryPermissions.StockView));
        await Task.Delay(300, Ct);
        factory.Publish(new LiveSignal(LiveTopic.Stock, [third], [], []));

        await listener.WaitForAsync(s => s.TouchesProduct(third));
        Assert.False(listener.Closed.IsCompleted);
        browser.Dispose();
    }

    private const string HubConnectionStateConnected = "Connected";

    private async Task<HttpStatusCode?> RefusalAsync(BrowserClient browser)
    {
        await using var listener = LiveListener.Create(factory, browser);
        try
        {
            await listener.Connection.StartAsync(Ct);
            return null;
        }
        catch (HttpRequestException refused)
        {
            return refused.StatusCode;
        }
    }

    private static string Code() => "H" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
}

/// <summary>A connection outlives neither its maximum age nor the cookie it started with (issue 17, K6.4).</summary>
public sealed class LiveConnectionLifetimeTests(ShortLivedHubApiFactory factory) : IClassFixture<ShortLivedHubApiFactory>
{
    [Fact]
    public async Task A_connection_older_than_the_maximum_is_cut()
    {
        var admin = await factory.AdministratorAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await listener.AssertCutAsync(TimeSpan.FromSeconds(8));
    }
}
