using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The API as it runs on the server (T1-18): the Production environment with its settings, on a real Kestrel port of this
/// computer, spoken to over plain http the way the reverse proxy does.
/// </summary>
public class SiteApiFactory : OtomasyonApiFactory
{
    public const string Host = "stok.example.com.tr";

    public const string Origin = $"https://{Host}";

    public SiteApiFactory() => UseKestrel(0);

    /// <summary>The folder of the Data Protection keys, made for this factory and removed with it.</summary>
    public string KeysPath { get; } = Directory.CreateTempSubdirectory("otomasyon-keys-").FullName;

    /// <summary>Settings of a derived factory, over the ones the server has; null leaves a setting out.</summary>
    protected virtual IEnumerable<(string Key, string? Value)> Settings => [];

    /// <summary>Where the proxy reaches the application.</summary>
    public Uri Address
    {
        get
        {
            StartServer();
            return new Uri(Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment("Production");
        var settings = new Dictionary<string, string?>
        {
            ["Site:Origin"] = Origin,
            ["AllowedHosts"] = Host,
            ["DataProtection:KeysPath"] = KeysPath,
        };
        foreach (var (key, value) in Settings)
        {
            settings[key] = value;
        }

        foreach (var (key, value) in settings.Where(s => s.Value is not null))
        {
            builder.UseSetting(key, value);
        }
    }

    /// <summary>What the proxy sends on for a visitor from <paramref name="forwardedFor"/>.</summary>
    public HttpRequestMessage Proxied(HttpMethod method, string path, string? forwardedFor = "85.99.1.2", string proto = "https")
    {
        var request = new HttpRequestMessage(method, new Uri(Address, path)) { Headers = { Host = Host } };
        request.Headers.Add("X-Forwarded-Proto", proto);
        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        return request;
    }

    public HttpRequestMessage ProxiedLogin(string userName, string password, string? forwardedFor = "85.99.1.2")
    {
        var request = Proxied(HttpMethod.Post, "/api/auth/login", forwardedFor);
        request.Content = JsonContent.Create(new LoginRequest(userName, password));
        return request;
    }

    /// <summary>A client that follows nothing and keeps nothing, so a test sees each answer as it is.</summary>
    public static HttpClient PlainClient() => new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Directory.Delete(KeysPath, recursive: true);
    }

    /// <summary>The cookies an answer set, as a <c>Cookie</c> header sends them back.</summary>
    public static string CookiesOf(HttpResponseMessage response) =>
        string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(line => line.Split(';', 2)[0]));
}
