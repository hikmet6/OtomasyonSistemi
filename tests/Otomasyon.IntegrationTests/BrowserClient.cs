using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A test client that keeps its cookies itself, like one browser would, so a test can read the
/// device cookie's attributes, tamper with it or drop it. Each instance is one device.
/// </summary>
internal sealed class BrowserClient : IDisposable
{
    public const string DeviceCookie = "otomasyon.cihaz";

    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public BrowserClient(OtomasyonApiFactory factory, string? userAgent = null)
    {
        _http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        UserAgent = userAgent;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public string? UserAgent { get; set; }

    /// <summary>The address the server sees this browser connecting from (see <see cref="TestRemoteIpStartupFilter"/>); none by default.</summary>
    public string? RemoteIp { get; set; }

    /// <summary>The full <c>Set-Cookie</c> line the server last sent for each cookie.</summary>
    public Dictionary<string, string> SetCookieLines { get; } = new(StringComparer.Ordinal);

    public string? Cookie(string name) => _cookies.GetValueOrDefault(name);

    public void SetCookie(string name, string? value)
    {
        if (value is null)
        {
            _cookies.Remove(name);
        }
        else
        {
            _cookies[name] = value;
        }
    }

    public Task<HttpResponseMessage> LoginAsync(string userName, string password) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new LoginRequest(userName, password)) });

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    public async Task<T> GetFromJsonAsync<T>(string path)
    {
        using var response = await GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    public Task<HttpResponseMessage> PostAsJsonAsync<T>(string path, T body) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) });

    public Task<HttpResponseMessage> PutAsJsonAsync<T>(string path, T body) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) });

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        if (_cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        if (RemoteIp is not null)
        {
            request.Headers.TryAddWithoutValidation(TestRemoteIpStartupFilter.Header, RemoteIp);
        }

        if (UserAgent is not null)
        {
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        }

        var response = await _http.SendAsync(request, Ct);
        if (response.Headers.TryGetValues("Set-Cookie", out var lines))
        {
            foreach (var line in lines)
            {
                var pair = line.Split(';', 2)[0];
                var separator = pair.IndexOf('=', StringComparison.Ordinal);
                var name = pair[..separator];
                var value = pair[(separator + 1)..];
                SetCookieLines[name] = line;
                SetCookie(name, value.Length == 0 ? null : value);
            }
        }

        return response;
    }

    public void Dispose() => _http.Dispose();
}
