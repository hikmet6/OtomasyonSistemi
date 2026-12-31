using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Otomasyon.Api.Admin;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The command on the server for when nobody can sign in (T1-18), beside a running application on the same database, as it is used.
/// </summary>
public sealed class AdminCommandTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private const string NewPassword = "Yepyeni-sifre-9";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_waiting_device_of_an_administrator_is_approved_for_that_administrator_alone()
    {
        var admin = await factory.AdministratorAsync();
        var second = await AdministratorNamedAsync("cihaz.bekleyen");
        using var lost = new BrowserClient(factory);
        using (var waiting = await lost.LoginAsync(second.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        }

        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == second.Id);
        var listed = await RunAsync("status");
        var approved = await RunAsync("approve-device", device.Id.ToString(), "--kind", "phone");

        Assert.Contains(device.Id.ToString(), listed.Out, StringComparison.Ordinal);
        Assert.Contains("onay bekliyor", listed.Out, StringComparison.Ordinal);
        Assert.Equal(0, approved.Code);
        using var login = await lost.LoginAsync(second.UserName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var after = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.Id == device.Id);
        Assert.Equal((DeviceStatus.Approved, Channels.Phone, false), (after.Status, after.Kind, after.AllowAllUsers));
        Assert.Equal([second.Id], after.AllowedUsers.Select(u => u.Id));
        Assert.NotNull(after.UpdatedAt);
        Assert.Single(approved.Journal);
        Assert.Contains(device.Id.ToString(), approved.Journal[0], StringComparison.Ordinal);

        var again = await RunAsync("approve-device", device.Id.ToString(), "--kind", "desktop");
        Assert.Equal(1, again.Code);
        Assert.Empty(again.Journal);
    }

    [Fact]
    public async Task A_device_of_somebody_else_is_left_to_the_application()
    {
        var admin = await factory.AdministratorAsync();
        var seller = await TestUsers.CreateAsync(admin.Http, "cihazli.satis", []);
        using var phone = new BrowserClient(factory);
        using var waiting = await phone.LoginAsync(seller.UserName, TestUsers.Password);
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == seller.Id);

        var refused = await RunAsync("approve-device", device.Id.ToString(), "--kind", "phone");

        Assert.Equal(1, refused.Code);
        Assert.Contains("Yönetici", refused.Error, StringComparison.Ordinal);
        Assert.Equal(DeviceStatus.Pending, (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.Id == device.Id).Status);
    }

    [Fact]
    public async Task The_restriction_to_the_work_network_is_lifted()
    {
        var user = await AdministratorNamedAsync("agda.kalan", workNetworkOnly: true);

        var status = await RunAsync("status");
        var cleared = await RunAsync("clear-work-network", user.UserName);
        var again = await RunAsync("clear-work-network", user.UserName);

        Assert.Contains("yalnız işyeri ağından", status.Out, StringComparison.Ordinal);
        Assert.Equal(0, cleared.Code);
        var after = await UserAsync(user.Id);
        Assert.False(after.WorkNetworkOnly);
        Assert.NotNull(after.UpdatedAt);
        Assert.Null(after.UpdatedBy);
        Assert.Single(cleared.Journal);
        Assert.Equal(0, again.Code);
        Assert.Empty(again.Journal);
    }

    [Fact]
    public async Task A_passive_and_locked_administrator_can_sign_in_again()
    {
        var admin = await factory.AdministratorAsync();
        var user = await AdministratorNamedAsync("pasif.kilitli");
        using var browser = new BrowserClient(factory);
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await browser.LoginAsync(user.UserName, "Yanlis-sifre-1");
        }

        using (var locked = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        }

        Assert.Contains("kilitli", (await RunAsync("status")).Out, StringComparison.Ordinal);
        using (var passive = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(false)))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        var activated = await RunAsync("activate", user.UserName);

        Assert.Equal(0, activated.Code);
        Assert.Single(activated.Journal);
        // The password is accepted again; only its new device waits.
        using var login = await browser.LoginAsync(user.UserName, TestUsers.Password);
        Assert.Contains("onayı bekliyor", await login.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_password_ends_the_sessions_and_is_never_shown()
    {
        var user = await AdministratorNamedAsync("sifresini.unutan");
        using var browser = new BrowserClient(factory);
        using (var first = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        }

        var admin = await factory.AdministratorAsync();
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == user.Id);
        Assert.Equal(0, (await RunAsync("approve-device", device.Id.ToString(), "--kind", "desktop")).Code);
        using (var signedIn = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        }

        var reset = await RunAsync([NewPassword, NewPassword], "reset-password", user.UserName);

        Assert.Equal(0, reset.Code);
        using var me = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        using var login = await browser.LoginAsync(user.UserName, NewPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.DoesNotContain(NewPassword, reset.Out + reset.Error + string.Concat(reset.Journal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_mistyped_or_too_weak_changes_nothing()
    {
        var user = await AdministratorNamedAsync("yanlis.yazan");

        var differ = await RunAsync([NewPassword, "Baska-sifre-9"], "reset-password", user.UserName);
        var weak = await RunAsync(["kisa", "kisa"], "reset-password", user.UserName);
        var none = await RunAsync([string.Empty, string.Empty], "reset-password", user.UserName);

        Assert.All([differ, weak, none], r => Assert.Equal(1, r.Code));
        Assert.All([differ, weak, none], r => Assert.Empty(r.Journal));
        Assert.Contains("en az 8 karakter", weak.Error, StringComparison.Ordinal);
        using var browser = new BrowserClient(factory);
        using var login = await browser.LoginAsync(user.UserName, TestUsers.Password);
        Assert.Contains("onayı bekliyor", await login.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task From_a_pipe_the_password_is_one_line()
    {
        var user = await AdministratorNamedAsync("borudan.gelen");
        var io = new Recorded { In = new StringReader(NewPassword + "\r\nsonrası") };

        Assert.Equal(0, await RunAsync(io, "reset-password", user.UserName));

        using var browser = new BrowserClient(factory);
        using var login = await browser.LoginAsync(user.UserName, NewPassword);
        Assert.Contains("onayı bekliyor", await login.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("clear-work-network")]
    [InlineData("activate")]
    [InlineData("reset-password")]
    public async Task Only_administrators_are_changed(string command)
    {
        var admin = await factory.AdministratorAsync();
        var seller = await TestUsers.CreateAsync(admin.Http, $"satis.{command}", [], workNetworkOnly: true);

        var other = await RunAsync([NewPassword, NewPassword], command, seller.UserName);
        var unknown = await RunAsync([NewPassword, NewPassword], command, "boyle.biri.yok");

        Assert.Equal((1, 1), (other.Code, unknown.Code));
        Assert.Contains("Yönetici", other.Error, StringComparison.Ordinal);
        Assert.Contains("boyle.biri.yok", unknown.Error, StringComparison.Ordinal);
        Assert.Empty(other.Journal);
        Assert.True((await UserAsync(seller.Id)).WorkNetworkOnly);
    }

    [Theory]
    [InlineData]
    [InlineData("sil")]
    [InlineData("approve-device")]
    [InlineData("approve-device", "123", "--kind", "phone")]
    [InlineData("approve-device", "0199c0de-0000-7000-8000-000000000000", "--kind", "tablet")]
    [InlineData("activate")]
    [InlineData("reset-password", "yonetici", "Sifre-burada-1")]
    public async Task What_it_does_not_understand_is_answered_with_how_to_write_it(params string[] command)
    {
        var result = await RunAsync([NewPassword, NewPassword], command);

        Assert.Equal(2, result.Code);
        Assert.Contains("reset-password <kullanıcı>", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Sifre-burada-1", result.Out + result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_makes_no_database_and_says_what_is_missing()
    {
        var name = $"Otomasyon_Test_{Guid.NewGuid():N}";
        var connection = new SqlConnectionStringBuilder(factory.DatabaseConnection) { InitialCatalog = name }.ConnectionString;
        var io = new Recorded();

        var code = await AdminCommand.RunAsync(["status"], Configuration(connection), io, Ct);
        var unset = await AdminCommand.RunAsync(["status"], new ConfigurationBuilder().Build(), io, Ct);

        Assert.Equal((1, 1), (code, unset));
        Assert.Contains("ConnectionStrings__Otomasyon", io.ErrorText, StringComparison.Ordinal);
        await using var master = new SqlConnection(new SqlConnectionStringBuilder(connection) { InitialCatalog = "master" }.ConnectionString);
        await master.OpenAsync(Ct);
        await using var look = new SqlCommand("SELECT COUNT(*) FROM sys.databases WHERE name = @name", master);
        look.Parameters.AddWithValue("@name", name);
        Assert.Equal(0, await look.ExecuteScalarAsync(Ct));
    }

    private static IConfiguration Configuration(string connection) =>
        new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:Otomasyon", connection)]).Build();

    private Task<int> RunAsync(Recorded io, params string[] command) =>
        AdminCommand.RunAsync(command, Configuration(factory.DatabaseConnection), io, Ct);

    private Task<Result> RunAsync(params string[] command) => RunAsync([], command);

    private async Task<Result> RunAsync(string[] typed, string[] command) => await RunTypedAsync(typed, command);

    private Task<Result> RunAsync(string[] typed, string command, string user) => RunTypedAsync(typed, [command, user]);

    private async Task<Result> RunTypedAsync(string[] typed, string[] command)
    {
        var io = new Recorded { Typed = new Queue<string>(typed) };
        var code = await RunAsync(io, command);
        return new Result(code, io.OutText, io.ErrorText, io.Journal);
    }

    private async Task<UserSummary> AdministratorNamedAsync(string userName, bool workNetworkOnly = false)
    {
        var admin = await factory.AdministratorAsync();
        var role = (await admin.GetFromJsonAsync<List<RoleReference>>("/api/users/assignable-roles")).Single(r => r.Name == StartingRoles.Administrator);
        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, $"Test {userName}", TestUsers.Password, RoleIds: [role.Id], WorkNetworkOnly: workNetworkOnly));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        return (await create.Content.ReadFromJsonAsync<UserSummary>(Ct))!;
    }

    private async Task<UserSummary> UserAsync(Guid id) =>
        (await (await factory.AdministratorAsync()).GetFromJsonAsync<List<UserSummary>>("/api/users")).Single(u => u.Id == id);

    private sealed record Result(int Code, string Out, string Error, IReadOnlyList<string> Journal);

    private sealed class Recorded : IAdminTerminal
    {
        private readonly StringWriter output = new();
        private readonly StringWriter error = new();

        public Queue<string>? Typed { get; init; }

        public TextReader In { get; init; } = TextReader.Null;

        public List<string> Journal { get; } = [];

        public string OutText => output.ToString();

        public string ErrorText => error.ToString();

        public TextWriter Out => output;

        public TextWriter Error => error;

        public bool CanAsk => Typed is not null;

        public string AskHidden(string prompt) => Typed!.Dequeue();

        public bool WriteToJournal(string message)
        {
            Journal.Add(message);
            return true;
        }
    }
}
