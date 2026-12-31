using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>The application behind the reverse proxy of the server (T1-18): real Kestrel, the Production environment.</summary>
public sealed class SiteHostingTests(SiteApiFactory factory) : IClassFixture<SiteApiFactory>
{
    private const string OnlyFromWork = "yalnızca işyeri ağından";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_visitors_own_address_reaches_the_work_network_check()
    {
        var user = await RestrictedUserAsync();
        using var client = SiteApiFactory.PlainClient();

        using var inside = await client.SendAsync(factory.ProxiedLogin(user, TestUsers.Password, "203.0.113.20"), Ct);
        using var outside = await client.SendAsync(factory.ProxiedLogin(user, TestUsers.Password, "85.99.1.2"), Ct);

        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        Assert.Contains(OnlyFromWork, await outside.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_address_the_visitor_wrote_into_the_header_does_not_win_over_the_one_the_proxy_saw()
    {
        var user = await RestrictedUserAsync();
        using var client = SiteApiFactory.PlainClient();

        // The proxy writes the address it sees last, whatever stood there.
        using var login = await client.SendAsync(factory.ProxiedLogin(user, TestUsers.Password, "203.0.113.20, 85.99.1.2"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    [Fact]
    public async Task The_header_counts_only_from_this_computer()
    {
        var user = await RestrictedUserAsync();
        using var client = SiteApiFactory.PlainClient();
        using var request = factory.ProxiedLogin(user, TestUsers.Password, "203.0.113.20");
        request.Headers.Add(TestRemoteIpStartupFilter.Header, "85.99.1.2");

        using var login = await client.SendAsync(request, Ct);

        // Neither its address nor its "https" is believed, so it is sent to the public address like any plain request.
        Assert.Equal(HttpStatusCode.TemporaryRedirect, login.StatusCode);
        Assert.Equal($"{SiteApiFactory.Origin}/api/auth/login", login.Headers.Location?.OriginalString);
    }

    /// <summary>As it goes over the wire: a client library would write two values of a header into one line.</summary>
    [Theory]
    [InlineData("203.0.113.20", "85.99.1.2", "403")]
    [InlineData("85.99.1.2", "203.0.113.20", "200")]
    public async Task Of_two_header_lines_the_last_one_counts(string visitors, string proxys, string status)
    {
        var user = await RestrictedUserAsync();
        var body = JsonSerializer.Serialize(new LoginRequest(user, TestUsers.Password));
        using var socket = new TcpClient();
        await socket.ConnectAsync(factory.Address.Host, factory.Address.Port, Ct);
        await using var stream = socket.GetStream();

        await stream.WriteAsync(Encoding.UTF8.GetBytes(string.Join(
            "\r\n",
            "POST /api/auth/login HTTP/1.1", $"Host: {SiteApiFactory.Host}", "X-Forwarded-Proto: https", $"X-Forwarded-For: {visitors}", $"X-Forwarded-For: {proxys}",
            "Content-Type: application/json", $"Content-Length: {Encoding.UTF8.GetByteCount(body)}", "Connection: close", string.Empty, body)), Ct);
        using var reader = new StreamReader(stream);
        var answer = await reader.ReadToEndAsync(Ct);

        Assert.StartsWith($"HTTP/1.1 {status} ", answer, StringComparison.Ordinal);
        Assert.Equal(status == "403", answer.Contains(OnlyFromWork, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_cookies_of_a_sign_in_through_the_proxy_are_secure()
    {
        using var client = SiteApiFactory.PlainClient();

        using var login = await client.SendAsync(factory.ProxiedLogin(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookies = login.Headers.GetValues("Set-Cookie").ToList();
        Assert.Equal(2, cookies.Count);
        Assert.All(cookies, c => Assert.Contains("; secure", c, StringComparison.OrdinalIgnoreCase));
        Assert.All(cookies, c => Assert.Contains("; samesite=strict", c, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Answers_carry_the_security_headers_and_https_is_remembered()
    {
        using var client = SiteApiFactory.PlainClient();

        using var response = await client.SendAsync(factory.Proxied(HttpMethod.Get, "/api/health"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("max-age=31536000", Header(response, "Strict-Transport-Security"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("frame-ancestors 'none'", Header(response, "Content-Security-Policy"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("same-origin", Header(response, "Referrer-Policy"));
    }

    [Fact]
    public async Task Plain_http_is_sent_to_the_public_address_but_the_health_check_is_answered()
    {
        using var client = SiteApiFactory.PlainClient();

        using var page = await client.SendAsync(factory.Proxied(HttpMethod.Get, "/stok?a=1", proto: "http"), Ct);
        using var health = await client.SendAsync(factory.Proxied(HttpMethod.Get, "/api/health", forwardedFor: null, proto: "http"), Ct);

        Assert.Equal(HttpStatusCode.TemporaryRedirect, page.StatusCode);
        Assert.Equal($"{SiteApiFactory.Origin}/stok?a=1", page.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Theory]
    [InlineData(SiteApiFactory.Origin, true)]
    [InlineData("https://baska.example.com", false)]
    [InlineData("http://stok.example.com.tr", false)]
    public async Task The_live_hub_opens_a_web_socket_only_for_the_sites_own_pages(string origin, bool opens)
    {
        using var client = SiteApiFactory.PlainClient();
        using var login = await client.SendAsync(factory.ProxiedLogin(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct);
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.SetRequestHeader("Host", SiteApiFactory.Host);
        socket.Options.SetRequestHeader("X-Forwarded-Proto", "https");
        socket.Options.SetRequestHeader("Cookie", SiteApiFactory.CookiesOf(login));
        socket.Options.SetRequestHeader("Origin", origin);
        var address = new UriBuilder(new Uri(factory.Address, LiveWire.Path)) { Scheme = "ws" }.Uri;

        var refusal = await Record.ExceptionAsync(() => socket.ConnectAsync(address, Ct));

        Assert.Equal(opens ? HttpStatusCode.SwitchingProtocols : HttpStatusCode.Forbidden, socket.HttpStatusCode);
        Assert.Equal(opens, refusal is null);
    }

    [Fact]
    public async Task The_keys_of_the_cookies_are_kept_in_the_folder_of_the_settings()
    {
        using var client = SiteApiFactory.PlainClient();
        using var login = await client.SendAsync(factory.ProxiedLogin(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct);
        var cookie = SiteApiFactory.CookiesOf(login).Split("; ").Single(c => c.StartsWith(BrowserClient.DeviceCookie, StringComparison.Ordinal)).Split('=', 2)[1];

        // As the service reads it after a restart, or from another release's folder: only the keys and the name are the same.
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("Otomasyon").PersistKeysToFileSystem(new DirectoryInfo(factory.KeysPath));
        await using var later = services.BuildServiceProvider();
        var device = later.GetDataProtector("Otomasyon.Identity.DeviceCookie.v1").Unprotect(cookie);

        Assert.True(Guid.TryParseExact(device, "N", out _));
    }

    private static string Header(HttpResponseMessage response, string name) => Assert.Single(response.Headers.GetValues(name));

    /// <summary>A user who may sign in only from 203.0.113.0/24.</summary>
    private async Task<string> RestrictedUserAsync()
    {
        const string name = "isyerinden";
        await Gate.WaitAsync(Ct);
        try
        {
            using var admin = SiteApiFactory.PlainClient();
            using var login = await admin.SendAsync(factory.ProxiedLogin(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct);
            using var proxy = new HttpClient(new AsProxy(SiteApiFactory.CookiesOf(login)) { InnerHandler = new SocketsHttpHandler { UseCookies = false } }) { BaseAddress = factory.Address };
            var branches = await proxy.GetFromJsonAsync<List<BranchInfo>>("/api/branches", Ct);
            if (branches!.All(b => b.Code != "ISYERI"))
            {
                using var branch = await proxy.PostAsJsonAsync("/api/branches", new CreateBranchRequest("ISYERI", "İşyeri", BranchType.Store, ["203.0.113.0/24"]), Ct);
                Assert.Equal(HttpStatusCode.Created, branch.StatusCode);
                await TestUsers.CreateAsync(proxy, name, [], workNetworkOnly: true);
            }

            return name;
        }
        finally
        {
            Gate.Release();
        }
    }

    private sealed class AsProxy(string cookies) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Host = SiteApiFactory.Host;
            request.Headers.Add("X-Forwarded-Proto", "https");
            request.Headers.Add("X-Forwarded-For", "85.99.1.2");
            request.Headers.Add("Cookie", cookies);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
