using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The "Yalnızca işyeri ağından" flag on a user card: such a user may sign in only from an allowed IP
/// range of some location, and a user the system cannot place on any such network is refused.
/// </summary>
public sealed class WorkNetworkTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_flagged_user_signs_in_from_an_allowed_range_but_not_from_elsewhere()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "AGIRLIK1", "192.168.50.0/24");
        await TestUsers.CreateAsync(admin, "ofis.kisitli", [], workNetworkOnly: true);

        using var inside = await LoginAsync("ofis.kisitli", TestUsers.Password, "192.168.50.20");
        using var outside = await LoginAsync("ofis.kisitli", TestUsers.Password, "85.99.1.2");

        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        Assert.Contains("işyeri ağı", await outside.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_sign_in_opens_no_session()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "AGIRLIK2", "192.168.51.0/24");
        await TestUsers.CreateAsync(admin, "oturumsuz", [], workNetworkOnly: true);
        using var client = factory.CreateClient();

        using var login = await SendLoginAsync(client, "oturumsuz", TestUsers.Password, "85.99.1.2");
        using var me = await client.GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task A_flagged_user_whose_address_is_unknown_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "AGIRLIK3", "10.77.0.0/16");
        await TestUsers.CreateAsync(admin, "adres.yok", [], workNetworkOnly: true);

        using var login = await LoginAsync("adres.yok", TestUsers.Password, remoteIp: null);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    [Fact]
    public async Task An_ipv4_address_arriving_as_a_mapped_ipv6_address_still_matches()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "AGIRLIK4", "192.168.52.0/24");
        await TestUsers.CreateAsync(admin, "eslesen.alti", [], workNetworkOnly: true);

        using var login = await LoginAsync("eslesen.alti", TestUsers.Password, "::ffff:192.168.52.9");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task A_flagged_user_is_refused_everywhere_while_no_location_has_a_range()
    {
        // Its own database: the shared one gains locations with ranges as the other tests run.
        await using var own = new OtomasyonApiFactory();
        using var admin = await own.SignedInAsAdministratorAsync();
        using var branch = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("ARALIKSIZ", "Aralıksız", BranchType.Store), Ct);
        Assert.Equal(HttpStatusCode.Created, branch.StatusCode);
        await TestUsers.CreateAsync(admin, "aralik.yok", [], workNetworkOnly: true);
        using var client = own.CreateClient();

        using var login = await SendLoginAsync(client, "aralik.yok", TestUsers.Password, "192.168.1.1");

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    [Fact]
    public async Task A_user_without_the_flag_signs_in_from_anywhere()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "AGIRLIK5", "192.168.53.0/24");
        await TestUsers.CreateAsync(admin, "serbest.kullanici", []);

        using var outside = await LoginAsync("serbest.kullanici", TestUsers.Password, "85.99.1.2");
        using var unknown = await LoginAsync("serbest.kullanici", TestUsers.Password, remoteIp: null);

        Assert.Equal(HttpStatusCode.OK, outside.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
    }

    [Fact]
    public async Task A_wrong_password_is_reported_as_such_even_from_outside_the_network()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateBranchAsync(admin, "AGIRLIK6", "192.168.54.0/24");
        await TestUsers.CreateAsync(admin, "sifresi.yanlis", [], workNetworkOnly: true);

        using var login = await LoginAsync("sifresi.yanlis", "Yanlis-sifre-9", "85.99.1.2");

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task The_flag_is_part_of_the_user_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "bayrakli", [], workNetworkOnly: true);

        using var update = await admin.PutAsJsonAsync(
            $"/api/users/{user.Id}", new UpdateUserRequest(user.FullName, null, null, WorkNetworkOnly: false), Ct);
        var cleared = await update.Content.ReadFromJsonAsync<UserSummary>(Ct);
        using var again = await admin.PutAsJsonAsync(
            $"/api/users/{user.Id}", new UpdateUserRequest(user.FullName, null, null, WorkNetworkOnly: true), Ct);
        var set = await again.Content.ReadFromJsonAsync<UserSummary>(Ct);
        var listed = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!.Single(u => u.Id == user.Id);

        Assert.True(user.WorkNetworkOnly);
        Assert.False(cleared!.WorkNetworkOnly);
        Assert.True(set!.WorkNetworkOnly);
        Assert.True(listed.WorkNetworkOnly);
    }

    [Fact]
    public async Task An_update_that_leaves_the_flag_out_keeps_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "bayrak.kalir", [], workNetworkOnly: true);

        using var update = await admin.PutAsJsonAsync(
            $"/api/users/{user.Id}", new UpdateUserRequest("Yeni Ad", null, null), Ct);
        var updated = await update.Content.ReadFromJsonAsync<UserSummary>(Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("Yeni Ad", updated!.FullName);
        Assert.True(updated.WorkNetworkOnly);
    }

    [Fact]
    public async Task The_last_active_administrator_cannot_be_restricted_to_the_work_network()
    {
        await using var own = new OtomasyonApiFactory();
        using var admin = await own.SignedInAsAdministratorAsync();
        var me = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!.Single(u => u.UserName == OtomasyonApiFactory.AdminUserName);

        using var update = await admin.PutAsJsonAsync(
            $"/api/users/{me.Id}", new UpdateUserRequest(me.FullName, null, null, WorkNetworkOnly: true), Ct);

        await BranchTests.AssertValidationAsync(update, "workNetworkOnly");
    }

    private static async Task CreateBranchAsync(HttpClient admin, string code, params string[] ranges)
    {
        using var response = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest(code, code, BranchType.Store, ranges), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private Task<HttpResponseMessage> LoginAsync(string userName, string password, string? remoteIp) =>
        SendLoginAsync(factory.CreateClient(), userName, password, remoteIp);

    private static async Task<HttpResponseMessage> SendLoginAsync(HttpClient client, string userName, string password, string? remoteIp)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(userName, password)),
        };
        if (remoteIp is not null)
        {
            request.Headers.Add(TestRemoteIpStartupFilter.Header, remoteIp);
        }

        return await client.SendAsync(request, Ct);
    }
}
