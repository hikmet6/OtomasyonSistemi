using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A test client that keeps its cookies itself, like one browser would, so a test can read the
/// device cookie's attributes, tamper with it or drop it. Each instance is one device. <see cref="Http"/> is the same
/// browser as a plain <see cref="HttpClient"/> for the helpers that take one; <see cref="CookieHeader"/> hands its cookies
/// to another kind of client (the live hub's).
/// </summary>
internal sealed class BrowserClient : IDisposable
{
    public const string DeviceCookie = "otomasyon.cihaz";

    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public BrowserClient(OtomasyonApiFactory factory, string? userAgent = null)
    {
        _http = factory.CreateDefaultClient(new Uri("https://localhost"), new RedirectHandler(), new CookieJar(this));
        UserAgent = userAgent;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public string? UserAgent { get; set; }

    /// <summary>The address the server sees this browser connecting from (see <see cref="TestRemoteIpStartupFilter"/>); none by default.</summary>
    public string? RemoteIp { get; set; }

    /// <summary>The full <c>Set-Cookie</c> line the server last sent for each cookie.</summary>
    public Dictionary<string, string> SetCookieLines { get; } = new(StringComparer.Ordinal);

    /// <summary>This browser as an <see cref="HttpClient"/>: its requests carry and keep the same cookies.</summary>
    public HttpClient Http => _http;

    /// <summary>The <c>Cookie</c> header this browser sends now; null without cookies.</summary>
    public string? CookieHeader
    {
        get
        {
            lock (_gate)
            {
                return _cookies.Count == 0 ? null : string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}"));
            }
        }
    }

    public string? Cookie(string name)
    {
        lock (_gate)
        {
            return _cookies.GetValueOrDefault(name);
        }
    }

    public void SetCookie(string name, string? value)
    {
        lock (_gate)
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

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => _http.SendAsync(request, Ct);

    public void Dispose() => _http.Dispose();

    /// <summary>Adds the browser's cookies and headers to each request and keeps the cookies each response sets.</summary>
    private sealed class CookieJar(BrowserClient browser) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Remove("Cookie");
            if (browser.CookieHeader is { } cookies)
            {
                request.Headers.Add("Cookie", cookies);
            }

            if (browser.RemoteIp is not null)
            {
                request.Headers.TryAddWithoutValidation(TestRemoteIpStartupFilter.Header, browser.RemoteIp);
            }

            if (browser.UserAgent is not null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", browser.UserAgent);
            }

            var response = await base.SendAsync(request, cancellationToken);
            // The test server answers a request that was given up too; a browser takes no cookie from that.
            cancellationToken.ThrowIfCancellationRequested();
            if (response.Headers.TryGetValues("Set-Cookie", out var lines))
            {
                foreach (var line in lines)
                {
                    var pair = line.Split(';', 2)[0];
                    var separator = pair.IndexOf('=', StringComparison.Ordinal);
                    var name = pair[..separator];
                    var value = pair[(separator + 1)..];
                    lock (browser._gate)
                    {
                        browser.SetCookieLines[name] = line;
                    }

                    browser.SetCookie(name, value.Length == 0 ? null : value);
                }
            }

            return response;
        }
    }
}
