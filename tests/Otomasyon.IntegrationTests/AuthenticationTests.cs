using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class AuthenticationTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Api_rejects_a_request_without_a_session()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Administrator_created_at_setup_can_sign_in_and_see_their_profile()
    {
        using var client = factory.CreateClient();

        using var login = await client.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct);
        var me = await client.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(OtomasyonApiFactory.AdminUserName, me?.UserName);
        Assert.Equal("Test Yönetici", me?.FullName);
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        using var client = await factory.SignedInAsAdministratorAsync();

        using var logout = await client.PostAsync("/api/auth/logout", content: null, Ct);
        using var me = await client.GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/me")]
    [InlineData("/api/users")]
    public async Task User_data_in_responses_carries_no_password_material(string path)
    {
        using var client = await factory.SignedInAsAdministratorAsync();

        var json = await client.GetStringAsync(path, Ct);

        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stamp", json, StringComparison.OrdinalIgnoreCase);
    }
}
