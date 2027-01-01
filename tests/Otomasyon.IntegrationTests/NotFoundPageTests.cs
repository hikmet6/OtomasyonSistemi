using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Pages;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What an unknown address shows: the same page in every host, in the frame of that host. Drawn by the real router, because where the page's layout
/// comes from is the router's affair and has changed between versions of .NET 10. Pure.
/// </summary>
public sealed class NotFoundPageTests
{
    [Fact]
    public async Task The_browser_shows_it_inside_the_webs_shell()
    {
        var app = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.App", throwOnError: true)!;

        var html = await DrawnAsync(builder =>
        {
            builder.OpenComponent(0, app);
            builder.CloseComponent();
        });

        Assert.Contains("<title>Sayfa bulunamadı</title>", html, StringComparison.Ordinal);
        Assert.Matches("""app-content[^>]*>\s*<h4[^>]*>Sayfa bulunamadı</h4>\s*<p[^>]*>Aradığınız sayfa mevcut değil\.</p>\s*</div>""", html);
    }

    [Fact]
    public async Task Another_host_shows_it_inside_its_own_frame()
    {
        var html = await DrawnAsync(builder =>
        {
            builder.OpenComponent<Router>(0);
            builder.AddComponentParameter(1, nameof(Router.AppAssembly), typeof(NotFound).Assembly);
            builder.AddComponentParameter(2, nameof(Router.NotFoundPage), typeof(NotFound));
            builder.AddComponentParameter(3, nameof(Router.Found), (RenderFragment<RouteData>)(route => found =>
            {
                found.OpenComponent<RouteView>(0);
                found.AddComponentParameter(1, nameof(RouteView.RouteData), route);
                found.AddComponentParameter(2, nameof(RouteView.DefaultLayout), typeof(HostFrame));
                found.CloseComponent();
            }));
            builder.CloseComponent();
        });

        Assert.Matches("""^<title>Sayfa bulunamadı</title>\s*<section>\s*<h4[^>]*>Sayfa bulunamadı</h4>\s*<p[^>]*>Aradığınız sayfa mevcut değil\.</p>\s*</section>$""", html);
    }

    private static async Task<string> DrawnAsync(RenderFragment body)
    {
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton<NavigationManager, AtAnUnknownAddress>();
            services.AddSingleton<INavigationInterception, NoBrowser>();
            services.AddSingleton<IScrollToLocationHash, NoBrowser>();
            services.AddOtomasyonApiClients(_ => new HttpClient(new NoServer()) { BaseAddress = new Uri("https://localhost") });
        });
        return await screen.HtmlAsync(await screen.ShowAsync<Document>(new() { [nameof(Document.Body)] = body }));
    }

    /// <summary>The head, where a page's title goes, and the body, as index.html has them.</summary>
    private sealed class Document : ComponentBase
    {
        [Parameter]
        public required RenderFragment Body { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.AddContent(1, Body);
        }
    }

    private sealed class HostFrame : LayoutComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "section");
            builder.AddContent(1, Body);
            builder.CloseElement();
        }
    }

    private sealed class AtAnUnknownAddress : NavigationManager
    {
        public AtAnUnknownAddress() => Initialize("https://localhost/", "https://localhost/boyle-bir-sayfa-yok");
    }

    private sealed class NoBrowser : INavigationInterception, IScrollToLocationHash
    {
        public Task EnableNavigationInterceptionAsync() => Task.CompletedTask;

        public Task RefreshScrollPositionForHash(string locationAbsolute) => Task.CompletedTask;
    }

    private sealed class NoServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}
