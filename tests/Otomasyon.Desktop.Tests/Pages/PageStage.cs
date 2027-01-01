using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Tabs;
using Otomasyon.IntegrationTests;
using Otomasyon.Web.Http;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>Draws what stands in a tab without a web view: at an address, for a person with these permissions, over a server that answers nothing useful.</summary>
internal static class PageStage
{
    public static ComponentRenderer At(string address, IEnumerable<string>? permissions = null, Action<IServiceCollection>? add = null, Guid? userId = null) =>
        ComponentRenderer.CreateFor(permissions ?? [], services =>
        {
            services.AddSingleton<NavigationManager>(new StageNavigation(address));
            services.AddSingleton<INavigationInterception, NoBrowser>();
            services.AddSingleton<IScrollToLocationHash, NoBrowser>();
            services.AddSingleton<IErrorBoundaryLogger, NoLogger>();
            services.AddSingleton<SilentServer>();
            services.AddOtomasyonApiClients(provider => new HttpClient(provider.GetRequiredService<SilentServer>()) { BaseAddress = new Uri("https://localhost") });
            services.AddScoped<TabStage.Trace>();
            add?.Invoke(services);
        }, userId);

    public static StageNavigation Navigation(this ComponentRenderer screen) => (StageNavigation)screen.Service<NavigationManager>();

    /// <summary>A file of the page as the web view would get it.</summary>
    public static string File(string address)
    {
        using var reader = new StreamReader(new PageFiles().GetFileInfo(address).CreateReadStream());
        return reader.ReadToEnd();
    }

    /// <summary>What a person reads in this piece of a page.</summary>
    public static string Words(string html) => Regex.Replace(Regex.Replace(html, "<[^>]*>", " "), @"\s+", " ").Trim();

    private sealed class NoBrowser : INavigationInterception, IScrollToLocationHash
    {
        public Task EnableNavigationInterceptionAsync() => Task.CompletedTask;

        public Task RefreshScrollPositionForHash(string locationAbsolute) => Task.CompletedTask;
    }

    /// <summary>Blazor asks for one. It would write the text of an exception into the log, so nothing of ours may use it.</summary>
    private sealed class NoLogger : IErrorBoundaryLogger
    {
        public ValueTask LogErrorAsync(Exception exception) => throw new InvalidOperationException("Blazor's own log line was asked for.");
    }
}

/// <summary>Moves as the one of a web view does: whoever listens is asked first, and hears a link in full and a move by code as it was written.</summary>
internal sealed class StageNavigation : NavigationManager
{
    public StageNavigation(string address) => Initialize("https://0.0.0.1/", "https://0.0.0.1" + address);

    /// <summary>Where the page is, as an address of the app.</summary>
    public string Address => new Uri(Uri).PathAndQuery;

    /// <summary>How often the page asked to be loaded anew.</summary>
    public int Reloads { get; private set; }

    /// <summary>A press on a link of the page.</summary>
    public Task FollowLinkAsync(string address) => MoveAsync(ToAbsoluteUri(address).AbsoluteUri, link: true);

    protected override void NavigateToCore(string uri, NavigationOptions options) => _ = MoveAsync(uri, link: false);

    public override void Refresh(bool forceReload = false) => Reloads += forceReload ? 1 : 0;

    protected override void SetNavigationLockState(bool value)
    {
    }

    private async Task MoveAsync(string uri, bool link)
    {
        if (await NotifyLocationChangingAsync(uri, null, link))
        {
            Uri = ToAbsoluteUri(uri).AbsoluteUri;
            NotifyLocationChanged(link);
        }
    }
}

/// <summary>A server that is not there; it counts who asked.</summary>
internal sealed class SilentServer : HttpMessageHandler
{
    private int asked;

    public int Asked => asked;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref asked);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}
