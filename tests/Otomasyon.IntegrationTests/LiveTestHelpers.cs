using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The device flow for live tests (issue 17): users, devices approved with a kind, and the Identity module's answers to the
/// hub read the way the hub reads them.
/// </summary>
internal static class LiveDevices
{
    public const string Password = "Canli-sifre-1";

    public const string Phone =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A user with the login permission on every channel and the given grants (every channel unless said).</summary>
    public static async Task<UserSummary> CreateUserAsync(BrowserClient admin, string userName, params UserPermissionGrant[] grants)
    {
        using var create = await admin.PostAsJsonAsync("/api/users", new CreateUserRequest(userName, $"Test {userName}", Password));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var user = (await create.Content.ReadFromJsonAsync<UserSummary>(Ct))!;
        await SetGrantsAsync(admin, user.Id, [new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant), .. grants]);
        return user;
    }

    public static UserPermissionGrant Grant(string key, Channels channels = Channels.All) => new(key, channels, UserPermissionEffect.Grant);

    public static async Task SetGrantsAsync(BrowserClient admin, Guid userId, params UserPermissionGrant[] grants)
    {
        using var response = await admin.PutAsJsonAsync($"/api/users/{userId}/permissions", new SetUserPermissionsRequest(grants));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public static async Task SetBranchesAsync(BrowserClient admin, Guid userId, params Guid[] branchIds)
    {
        using var response = await admin.PutAsJsonAsync(
            $"/api/users/{userId}/branch-access",
            new SetUserBranchAccessRequest([.. branchIds.Select(id => new UserBranchAccessEntry(id, BranchAccessLevel.View))]));
        Assert.True(response.IsSuccessStatusCode, $"Setting branch access answered {(int)response.StatusCode}.");
    }

    /// <summary>
    /// A new browser for the user: it signs in (registering a pending device), the administrator approves the device with
    /// the kind (open to everyone unless <paramref name="allowedUserIds"/>), and it signs in again.
    /// </summary>
    public static async Task<(BrowserClient Browser, Guid DeviceId)> SignedInOnNewDeviceAsync(
        OtomasyonApiFactory factory, BrowserClient admin, string userName, Channels kind = Channels.Computer, IReadOnlyList<Guid>? allowedUserIds = null)
    {
        var browser = new BrowserClient(factory, kind == Channels.Phone ? Phone : null);
        using var waiting = await browser.LoginAsync(userName, Password);
        Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");
        var device = devices.Where(d => d.Status == DeviceStatus.Pending && d.RequestedBy?.UserName == userName).OrderByDescending(d => d.CreatedAt).First();
        await ApproveAsync(admin, device.Id, kind, allowedUserIds);

        using var login = await browser.LoginAsync(userName, Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (browser, device.Id);
    }

    public static async Task ApproveAsync(BrowserClient admin, Guid deviceId, Channels kind, IReadOnlyList<Guid>? allowedUserIds = null)
    {
        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{deviceId}/approve",
            new ApproveDeviceRequest($"Cihaz {deviceId.ToString("N")[..6]}", kind, null, allowedUserIds is null, allowedUserIds));
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
    }

    public static async Task RevokeAsync(BrowserClient admin, Guid deviceId)
    {
        using var revoke = await admin.PostAsJsonAsync($"/api/devices/{deviceId}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
    }

    /// <summary>What <see cref="ILiveAccess.IdentifyAsync"/> answers for a request carrying this browser's cookies.</summary>
    public static async Task<LiveIdentity?> IdentifyAsync(OtomasyonApiFactory factory, BrowserClient browser)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost");
        if (browser.CookieHeader is { } cookies)
        {
            http.Request.Headers.Cookie = cookies;
        }

        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = http;
        try
        {
            var session = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if (session.Succeeded)
            {
                http.User = session.Principal;
            }

            return await scope.ServiceProvider.GetRequiredService<ILiveAccess>().IdentifyAsync(Ct);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    /// <summary>What <see cref="ILiveAccess.ReadAsync"/> answers outside any request, as the hub asks it.</summary>
    public static async Task<LiveAccess> ReadAsync(OtomasyonApiFactory factory, LiveIdentity identity)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILiveAccess>().ReadAsync(identity, Ct);
    }
}
