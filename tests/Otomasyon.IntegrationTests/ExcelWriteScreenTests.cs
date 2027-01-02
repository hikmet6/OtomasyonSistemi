using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Excel;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Pages;
using Otomasyon.Web.Ui.Pages.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>"Excel İçe Aktar" in the browser while a list is being written: who may leave it, and what is said. Drawn by the web's own router, whose redirect is part of it. Pure.</summary>
public sealed class ExcelWriteScreenTests
{
    private const string Question = "Liste yazılıyor";

    [Fact]
    public async Task Who_signs_out_during_a_write_comes_to_the_sign_in_without_another_word()
    {
        await using var web = await Web.WritingAsync();

        var leaving = web.SignOutAsync();
        Assert.Contains(Question, await web.HtmlAsync(), StringComparison.Ordinal);
        await web.Screen.ClickAsync("Çık");
        await leaving;

        Assert.Equal("giris", web.Page);
        Assert.Empty(web.Said);
        Assert.Single(web.Screen.Parts<Login>());
        Assert.Empty(web.Screen.Parts<ExcelImportPage>());
    }

    [Fact]
    public async Task Who_stays_is_still_signed_in_and_the_write_is_still_there()
    {
        await using var web = await Web.WritingAsync();

        var leaving = web.SignOutAsync();
        await web.Screen.ClickAsync("Bekle");
        await leaving;

        Assert.Equal("excel", web.Page);
        Assert.False(web.IsSignedOut);
        Assert.Single(web.Screen.Parts<ExcelImportPage>());
    }

    /// <summary>Nothing is left to stay for: the page is gone with the session, and a refusal would leave the person in front of an empty one.</summary>
    [Fact]
    public async Task A_session_that_ends_during_a_write_leads_to_the_sign_in()
    {
        await using var web = await Web.WritingAsync();

        await web.EndSessionAsync();

        Assert.Equal("giris?returnUrl=%2Fexcel", web.Page);
        Assert.Empty(web.Said);
        Assert.Single(web.Screen.Parts<Login>());
    }

    [Fact]
    public async Task A_link_is_refused_as_long_as_the_write_runs()
    {
        await using var web = await Web.WritingAsync();

        await web.GoAsync("bildirimler");
        Assert.Equal("excel", web.Page);
        Assert.Equal(["Yazma sürüyor; bitince sayfadan ayrılabilirsiniz."], web.Said);

        await web.EndWriteAsync();
        await web.GoAsync("bildirimler");
        Assert.Equal("bildirimler", web.Page);
    }

    /// <summary>A browser with somebody signed in, and a server that has not answered the write yet.</summary>
    private sealed class Web : IAsyncDisposable
    {
        private readonly TaskCompletionSource<object> written = new();
        private readonly Server server = new();
        private readonly Browser browser = new();
        private readonly object person;
        private HtmlRootComponent root;
        private Task writing = Task.CompletedTask;

        private Web()
        {
            var type = ClientType("CookieAuthenticationStateProvider");
            person = Activator.CreateInstance(type, new HttpClient(server) { BaseAddress = new Uri("https://localhost") })!;
            Screen = ComponentRenderer.Create(services =>
            {
                services.AddAuthorizationCore();
                services.AddOtomasyonUi();
                services.AddOtomasyonApiClients(_ => new HttpClient(server, disposeHandler: false) { BaseAddress = new Uri("https://localhost") });
                services.AddSingleton<NavigationManager>(browser);
                services.AddSingleton<INavigationInterception, NoBrowser>();
                services.AddSingleton<IScrollToLocationHash, NoBrowser>();
                services.AddSingleton((AuthenticationStateProvider)person);
                services.AddSingleton((IAuthClient)person);
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IExcelClient>((name, args) => name switch
                {
                    nameof(IExcelClient.TemplatesAsync) => Task.FromResult<object>(
                        ApiResult<IReadOnlyList<ImportTemplateInfo>>.Success([new("urunler", "Ürünler", [], CanImport: true, CanExport: true, SupportsUpdate: true)])),
                    nameof(IExcelClient.ImportAsync) => args[4] is null ? Task.FromResult<object>(Report(isWritten: false)) : written.Task,
                    _ => throw new NotSupportedException(name),
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        /// <summary>Where the browser is, without the address of the server.</summary>
        public string Page => browser.ToBaseRelativePath(browser.Uri);

        public bool IsSignedOut => server.IsSignedOut;

        /// <summary>The words that came up at the edge of the screen.</summary>
        public IReadOnlyList<string?> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(said => said.Message)];

        public static async Task<Web> WritingAsync()
        {
            var web = new Web();
            web.root = await web.Screen.ShowAsync<CascadingAuthenticationState>(new()
            {
                [nameof(CascadingAuthenticationState.ChildContent)] = (RenderFragment)(app =>
                {
                    app.OpenComponent(0, ClientType("App"));
                    app.CloseComponent();
                }),
            });
            // It stands in a menu of the frame that is closed.
            await web.Screen.ShowAsync<SignOutItem>([]);
            await web.Screen.RunAsync(() => web.Screen.Parts<InputFile>().Single().OnChange.InvokeAsync(new InputFileChangeEventArgs([new PickedList()])));
            await web.Screen.ClickAsync("Dene");
            web.writing = web.Screen.ClickAsync("Onayla ve yaz");
            return web;
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task SignOutAsync() => Screen.RunAsync(() => Screen.Parts<MudMenuItem>().Single(item => item.Icon == Icons.Material.Filled.Logout).OnClick.InvokeAsync(new()));

        public Task EndSessionAsync() => Screen.RunAsync(() =>
        {
            ((ISessionEndListener)person).MarkSignedOut();
            return Task.CompletedTask;
        });

        public Task GoAsync(string page) => Screen.RunAsync(() => browser.GoAsync(page));

        public Task EndWriteAsync()
        {
            written.TrySetResult(Report(isWritten: true));
            return writing;
        }

        public async ValueTask DisposeAsync()
        {
            await EndWriteAsync();
            await Screen.DisposeAsync();
            server.Dispose();
        }

        private static Type ClientType(string name) => Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client." + name, throwOnError: true)!;

        private static ApiResult<ImportReport> Report(bool isWritten) =>
            ApiResult<ImportReport>.Success(new("urunler", ImportMode.AddOnly, isWritten, "ozet", Guid.Empty, 1, 1, 0, 0, 0, [], 0, [], []));
    }

    /// <summary>Asks the page before it goes, also of a move by code, as the one of the browser does.</summary>
    private sealed class Browser : NavigationManager
    {
        public Browser() => Initialize("https://localhost/", "https://localhost/excel");

        public async Task GoAsync(string page)
        {
            if (await NotifyLocationChangingAsync(page, null, isNavigationIntercepted: false))
            {
                Uri = ToAbsoluteUri(page).AbsoluteUri;
                NotifyLocationChanged(isInterceptedLink: false);
            }
        }

        protected override void NavigateToCore(string uri, NavigationOptions options) => _ = GoAsync(uri);

        protected override void SetNavigationLockState(bool value)
        {
        }
    }

    private sealed class NoBrowser : INavigationInterception, IScrollToLocationHash
    {
        public Task EnableNavigationInterceptionAsync() => Task.CompletedTask;

        public Task RefreshScrollPositionForHash(string locationAbsolute) => Task.CompletedTask;
    }

    /// <summary>It knows who is signed in, and nothing else.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public bool IsSignedOut { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            IsSignedOut |= path == "/api/auth/logout";
            return Task.FromResult(path == "/api/auth/me" && !IsSignedOut
                ? new HttpResponseMessage { Content = JsonContent.Create(new CurrentUserResponse(Guid.NewGuid(), "ayse", "Test ayse", [], [])) }
                : new HttpResponseMessage(path == "/api/auth/logout" ? HttpStatusCode.NoContent : HttpStatusCode.ServiceUnavailable));
        }
    }

    private sealed class PickedList : IBrowserFile
    {
        public string Name => "urunler.xlsx";

        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;

        public long Size => 1;

        public string ContentType => ExcelFile.ContentType;

        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream([1]);
    }
}
