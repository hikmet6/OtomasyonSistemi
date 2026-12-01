using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

internal static class TestClients
{
    /// <summary>A client holding a session for the given user; fails the test if sign-in fails.</summary>
    public static async Task<HttpClient> SignedInAsync(this OtomasyonApiFactory factory, string userName, string password)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(userName, password), TestContext.Current.CancellationToken);
        Assert.True(login.IsSuccessStatusCode, $"Sign-in as '{userName}' failed with {(int)login.StatusCode}.");
        return client;
    }

    public static Task<HttpClient> SignedInAsAdministratorAsync(this OtomasyonApiFactory factory) =>
        factory.SignedInAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);
}
