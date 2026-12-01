using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class UserManagementTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Password = "Depo-sifre-1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Administrator_can_create_a_user_who_can_then_sign_in()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        var canSignIn = roles!.Single(role => role.Name == "Depo Personeli");

        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest("depo.bir", "Depo Personeli Bir", Password, RoleIds: [canSignIn.Id]), Ct);
        using var user = factory.CreateClient();
        using var login = await user.PostAsJsonAsync("/api/auth/login", new LoginRequest("depo.bir", Password), Ct);

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Administrator_can_change_a_users_name_email_and_phone()
    {
        var created = await CreateUserAsync("kart.duzenle");
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var update = await admin.PutAsJsonAsync(
            $"/api/users/{created.Id}", new UpdateUserRequest("Kart Düzenlendi", "kart@ornek.com.tr", "05321234567"), Ct);
        var list = await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var row = Assert.Single(list!, user => user.Id == created.Id);
        Assert.Equal(("Kart Düzenlendi", "kart@ornek.com.tr", "05321234567"), (row.FullName, row.Email, row.PhoneNumber));
    }

    [Fact]
    public async Task User_management_needs_a_session()
    {
        using var anonymous = factory.CreateClient();

        using var list = await anonymous.GetAsync("/api/users", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    [Fact]
    public async Task A_user_without_the_administrator_role_cannot_create_users()
    {
        await CreateUserAsync("satis.bir");
        using var user = await factory.SignedInAsync("satis.bir", Password);

        using var create = await user.PostAsJsonAsync(
            "/api/users", new CreateUserRequest("baska.biri", "Başka Biri", Password), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_for_the_right_password()
    {
        await CreateUserAsync("kilit.deneme");
        using var client = factory.CreateClient();

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var wrong = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("kilit.deneme", "Yanlis-sifre-9"), Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        // The fifth failure locks the account and says so straight away.
        using var fifth = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("kilit.deneme", "Yanlis-sifre-9"), Ct);
        using var right = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("kilit.deneme", Password), Ct);

        Assert.Equal(HttpStatusCode.Locked, fifth.StatusCode);
        Assert.Equal(HttpStatusCode.Locked, right.StatusCode);
    }

    [Fact]
    public async Task Deactivated_user_loses_their_open_session_and_cannot_sign_in_again()
    {
        var created = await CreateUserAsync("pasif.olacak");
        using var user = await factory.SignedInAsync("pasif.olacak", Password);
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var deactivate = await admin.PutAsJsonAsync(
            $"/api/users/{created.Id}/status", new SetUserStatusRequest(IsActive: false), Ct);
        using var openSession = await user.GetAsync("/api/auth/me", Ct);
        using var freshClient = factory.CreateClient();
        using var login = await freshClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("pasif.olacak", Password), Ct);

        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, openSession.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task Administrator_password_reset_replaces_the_old_password_and_ends_open_sessions()
    {
        var created = await CreateUserAsync("sifre.unutan");
        using var user = await factory.SignedInAsync("sifre.unutan", Password);
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var reset = await admin.PostAsJsonAsync(
            $"/api/users/{created.Id}/password", new ResetPasswordRequest("Yeni-sifre-2"), Ct);
        using var openSession = await user.GetAsync("/api/auth/me", Ct);
        using var freshClient = factory.CreateClient();
        using var oldLogin = await freshClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("sifre.unutan", Password), Ct);
        using var newLogin = await freshClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("sifre.unutan", "Yeni-sifre-2"), Ct);

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, openSession.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task User_list_shows_the_roles_of_each_user()
    {
        var created = await CreateUserAsync("rol.gosterim");
        using var admin = await factory.SignedInAsAdministratorAsync();

        var list = await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct);

        var row = Assert.Single(list!, user => user.Id == created.Id);
        Assert.Equal(["Depo Personeli"], row.Roles.Select(role => role.Name));
        Assert.Equal(["Depo Personeli"], created.Roles.Select(role => role.Name));
        var administrator = Assert.Single(list!, user => user.UserName == OtomasyonApiFactory.AdminUserName);
        Assert.Equal(["Yönetici"], administrator.Roles.Select(role => role.Name));
    }

    [Fact]
    public async Task User_list_shows_who_created_and_who_last_changed_each_user()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var administrator = await admin.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct);
        var before = DateTimeOffset.UtcNow.AddSeconds(-5);

        var created = await CreateUserAsync("denetim.deneme");
        using var change = await admin.PutAsJsonAsync(
            $"/api/users/{created.Id}/status", new SetUserStatusRequest(IsActive: false), Ct);
        var list = await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct);

        var row = Assert.Single(list!, user => user.UserName == "denetim.deneme");
        Assert.Equal(administrator!.Id, row.CreatedBy);
        Assert.InRange(row.CreatedAt, before, DateTimeOffset.UtcNow.AddSeconds(5));
        Assert.Equal(administrator.Id, row.UpdatedBy);
        Assert.NotNull(row.UpdatedAt);
    }

    [Theory]
    [InlineData("sifre.uygun", "abcdefg1", HttpStatusCode.Created)]
    [InlineData("sifre.kisa", "abcdef1", HttpStatusCode.BadRequest)]
    [InlineData("sifre.rakamsiz", "abcdefgh", HttpStatusCode.BadRequest)]
    public async Task Passwords_need_eight_characters_with_a_digit_and_a_lowercase_letter(
        string userName, string password, HttpStatusCode expected)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, "Şifre Deneme", password), Ct);

        Assert.Equal(expected, create.StatusCode);
    }

    private async Task<UserSummary> CreateUserAsync(string userName)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        var canSignIn = roles!.Single(role => role.Name == "Depo Personeli");
        using var response = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, $"Test {userName}", Password, RoleIds: [canSignIn.Id]), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserSummary>(Ct))!;
    }
}
