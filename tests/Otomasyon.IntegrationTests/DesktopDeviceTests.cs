using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>A device of the desktop app on the Cihazlar screen's endpoints: what it is was settled at its registration (ADR 0004).</summary>
public sealed class DesktopDeviceTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    [Theory]
    [InlineData(Channels.Phone)]
    [InlineData(Channels.Computer)]
    [InlineData(Channels.None)]
    [InlineData(Channels.DesktopApp | Channels.Computer)]
    public async Task An_apps_device_gets_no_other_kind(Channels kind)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, $"uygulama.turu.{(int)kind}", []);
        var (app, deviceId) = await DesktopDevices.WaitingAsync(factory, admin, user.UserName);

        using var pending = await ApproveAsync(admin, deviceId, kind);
        await LiveDevices.ApproveAsync(admin, deviceId, Channels.DesktopApp);
        using var approved = await ApproveAsync(admin, deviceId, kind);

        await BranchTests.AssertValidationAsync(pending, "kind");
        await BranchTests.AssertValidationAsync(approved, "kind");
        Assert.Equal(Channels.DesktopApp, (await DesktopDevices.OfAsync(admin, user.UserName)).Kind);
        app.Dispose();
    }

    [Fact]
    public async Task A_browsers_device_does_not_become_the_apps()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "tarayici.turu", []);
        using var browser = new BrowserClient(factory, DesktopClient.Agent); // what it calls itself decides nothing
        using var waiting = await browser.LoginAsync(user.UserName, TestUsers.Password);
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == user.Id);

        using var pending = await ApproveAsync(admin, device.Id, Channels.DesktopApp);
        await LiveDevices.ApproveAsync(admin, device.Id, Channels.Phone);
        using var approved = await ApproveAsync(admin, device.Id, Channels.DesktopApp);

        Assert.Equal(Channels.None, device.Kind);
        await BranchTests.AssertValidationAsync(pending, "kind");
        await BranchTests.AssertValidationAsync(approved, "kind");
    }

    /// <summary>Even a genuine cookie or token for the other sort of device gives no channel: the kind has to fit the way in.</summary>
    [Fact]
    public async Task A_device_named_by_the_wrong_sort_of_client_does_not_count()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "ters.cihaz", []);
        var (app, appDevice) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        using var browser = new BrowserClient(factory);
        using (var waiting = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        }

        var browserDevice = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"))
            .Single(d => d.RequestedBy?.Id == user.Id && d.Kind == Channels.None).Id;
        await LiveDevices.ApproveAsync(admin, browserDevice, Channels.Computer);
        using (var login = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var protection = factory.Services.GetRequiredService<IDataProtectionProvider>();
        browser.SetCookie(BrowserClient.DeviceCookie, protection.CreateProtector("Otomasyon.Identity.DeviceCookie.v1").Protect(appDevice.ToString("N")));
        using var me = await browser.GetAsync("/api/auth/me");
        using var other = new DesktopClient(factory)
        {
            DeviceToken = protection.CreateProtector("Otomasyon.Identity.DesktopDevice.v1").Protect(browserDevice.ToString("N")),
        };
        using var signIn = await other.LoginAsync(user.UserName, TestUsers.Password);

        Assert.Equal(HttpStatusCode.Forbidden, me.StatusCode);
        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(signIn, LoginProblem.DeviceStatus)); // a new device, not the browser's
        app.Dispose();
    }

    private static Task<HttpResponseMessage> ApproveAsync(BrowserClient admin, Guid deviceId, Channels kind) =>
        admin.PostAsJsonAsync($"/api/devices/{deviceId}/approve", new ApproveDeviceRequest("Cihaz", kind, null, AllowAllUsers: true, null));
}
