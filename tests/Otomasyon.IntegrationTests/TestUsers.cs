using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

internal static class TestUsers
{
    public const string Password = "Deneme-sifre-1";

    /// <summary>
    /// Creates a user holding the login permission on every channel plus the given permissions (granted
    /// personally on every channel), and returns a client signed in as that user.
    /// </summary>
    public static async Task<(UserSummary User, HttpClient Client)> SignedInWithAsync(
        this OtomasyonApiFactory factory, HttpClient admin, string userName, params string[] permissions)
    {
        var user = await CreateAsync(admin, userName, permissions);
        return (user, await factory.SignedInAsync(userName, Password));
    }

    public static async Task<UserSummary> CreateAsync(
        HttpClient admin, string userName, string[] permissions, bool workNetworkOnly = false)
    {
        var ct = TestContext.Current.CancellationToken;
        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, $"Test {userName}", Password, WorkNetworkOnly: workNetworkOnly), ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var user = (await create.Content.ReadFromJsonAsync<UserSummary>(ct))!;

        UserPermissionGrant[] grants =
            [.. permissions.Prepend(IdentityPermissions.Login).Select(key => new UserPermissionGrant(key, Channels.All, UserPermissionEffect.Grant))];
        using var grant = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(grants), ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        return user;
    }
}
