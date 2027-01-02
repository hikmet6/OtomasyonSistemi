using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The live connection of the browser beside its sign-in, as the program there makes them, against the real host over long polling: who is
/// signed in in one browser, one person after the other. Both classes are internal to the WebAssembly project (whose <c>Program</c> would
/// clash with the API's), so they are reached by reflection.
/// </summary>
public sealed class BrowserLiveTransportTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>After a sign-out SignalR closes its connection with two requests, one after the other, that no session stands behind any more.</summary>
    [Theory]
    [InlineData("POST")]
    [InlineData("DELETE")]
    public async Task The_next_person_stays_signed_in_when_the_closing_of_the_connection_before_is_answered_late(string request)
    {
        var (first, next) = (await PersonAsync($"canli.onceki.{request}"), await PersonAsync($"canli.sonraki.{request}"));
        await using var page = await OpenAsync(first);
        await page.SignInAsync(first);

        var late = page.Network.Hold(request);
        await page.SignOutAsync();
        var closing = page.Closing;
        Assert.Equal(HttpStatusCode.Unauthorized, await late.Answer.WaitAsync(LiveListener.Patience, Ct));
        await page.SignInAsync(next);
        late.LetGo();
        await closing;

        Assert.Equal([first.UserName, null, next.UserName], page.SignedIn);
    }

    [Fact]
    public async Task A_session_the_server_ends_signs_the_person_out_over_the_connection_in_use()
    {
        var person = await PersonAsync("canli.biten");
        await using var page = await OpenAsync(person);
        await page.SignInAsync(person);

        using var reset = await (await factory.AdministratorAsync()).PostAsJsonAsync($"/api/users/{person.Id}/password", new ResetPasswordRequest("Yeni-sifre-12"));
        Assert.True(reset.IsSuccessStatusCode);

        await UntilAsync(() => page.SignedIn.Count > 1);
        // Signed out, the page stops the connection, and the refusals its closing still gets are nobody's any more.
        await page.Closing;
        Assert.Equal([person.UserName, null], page.SignedIn);
    }

    private async Task<UserSummary> PersonAsync(string userName) => await LiveDevices.CreateUserAsync(await factory.AdministratorAsync(), userName.ToLowerInvariant());

    /// <summary>The program in a browser on a computer that is open to everyone.</summary>
    private async Task<Page> OpenAsync(UserSummary person)
    {
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, await factory.AdministratorAsync(), person.UserName);
        return new Page(await Network.OpenAsync(browser));
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        var deadline = DateTime.UtcNow + LiveListener.Patience;
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "It did not happen in time.");
            await Task.Delay(20, Ct);
        }
    }

    /// <summary>The program in the browser without its screens: put together as its <c>Program</c> does, and connected while somebody is signed in, as its layout does.</summary>
    private sealed class Page : IAsyncDisposable
    {
        private readonly ServiceProvider services;
        private readonly List<string?> signedIn = [];

        public Page(Network network)
        {
            Network = network;
            var session = InClient("CookieAuthenticationStateProvider");
            services = new ServiceCollection()
                .AddSingleton(sp => new HttpClient(new SessionExpiryHandler(sp.GetRequiredService<ISessionEndListener>) { InnerHandler = new HttpClientHandler() }) { BaseAddress = network.Address })
                .AddSingleton(session)
                .AddSingleton(sp => (AuthenticationStateProvider)sp.GetRequiredService(session))
                .AddSingleton(sp => (IAuthClient)sp.GetRequiredService(session))
                .AddSingleton(sp => (ISessionEndListener)sp.GetRequiredService(session))
                .AddSingleton<NavigationManager>(new At(network.Address))
                .AddSingleton<IJSRuntime, NoScripts>()
                .AddSingleton(typeof(ILiveTransport), InClient("BrowserLiveTransport"))
                .BuildServiceProvider();
            services.GetRequiredService<AuthenticationStateProvider>().AuthenticationStateChanged += async state =>
            {
                var name = (await state).User.Identity?.Name;
                if (name is null)
                {
                    Closing = Live.StopAsync();
                }
                else
                {
                    await Live.StartAsync();
                }

                lock (signedIn)
                {
                    signedIn.Add(name);
                }
            };
        }

        public Network Network { get; }

        public ILiveTransport Live => services.GetRequiredService<ILiveTransport>();

        /// <summary>The last closing of the live connection; the program does not wait for it.</summary>
        public Task Closing { get; private set; } = Task.CompletedTask;

        /// <summary>Whom the screens saw signed in, one after the other; null for nobody.</summary>
        public IReadOnlyList<string?> SignedIn
        {
            get
            {
                lock (signedIn)
                {
                    return [.. signedIn];
                }
            }
        }

        public async Task SignInAsync(UserSummary person)
        {
            Assert.Equal(LoginOutcome.Succeeded, await services.GetRequiredService<IAuthClient>().LoginAsync(person.UserName, LiveDevices.Password));
            await UntilAsync(() => SignedIn is [.., { } name] && name == person.UserName && Live.State == LiveConnectionState.Connected);
        }

        public Task SignOutAsync() => services.GetRequiredService<IAuthClient>().LogoutAsync();

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            await Network.DisposeAsync();
        }

        private static Type InClient(string name) => Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client." + name, throwOnError: true)!;
    }

    /// <summary>
    /// What is between the program and the server: the browser, whose cookies go with every request as they are at that moment, and a network
    /// on which an answer can be late. It lets no WebSocket through, so SignalR polls.
    /// </summary>
    private sealed class Network : IAsyncDisposable
    {
        private readonly BrowserClient browser;
        private readonly WebApplication door;
        private volatile Late? held;

        private Network(BrowserClient browser)
        {
            this.browser = browser;
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
            door = builder.Build();
            door.Run(PassAsync);
        }

        public Uri Address => new(door.Urls.Single());

        public static async Task<Network> OpenAsync(BrowserClient browser)
        {
            var network = new Network(browser);
            await network.door.StartAsync(Ct);
            return network;
        }

        /// <summary>Keeps back the answer to the next such request with which SignalR sends something or ends its connection.</summary>
        public Late Hold(string method) => held = new Late(method);

        public async ValueTask DisposeAsync()
        {
            await door.DisposeAsync();
            browser.Dispose();
        }

        private async Task PassAsync(HttpContext context)
        {
            var asked = context.Request;
            if (asked.Headers.Upgrade.Count > 0)
            {
                context.Response.StatusCode = StatusCodes.Status501NotImplemented;
                return;
            }

            using var request = new HttpRequestMessage(new HttpMethod(asked.Method), asked.Path + asked.QueryString);
            if (!HttpMethods.IsGet(asked.Method))
            {
                request.Content = new StreamContent(asked.Body);
                request.Content.Headers.TryAddWithoutValidation("Content-Type", asked.ContentType);
            }

            using var answer = await browser.Http.SendAsync(request, context.RequestAborted);
            if (held is { } late && late.Method == asked.Method && asked.Path == LiveWire.Path)
            {
                held = null;
                await late.KeepAsync(answer.StatusCode);
            }

            context.Response.StatusCode = (int)answer.StatusCode;
            if (await answer.Content.ReadAsByteArrayAsync(context.RequestAborted) is { Length: > 0 } body)
            {
                context.Response.ContentType = answer.Content.Headers.ContentType?.ToString();
                await context.Response.Body.WriteAsync(body, context.RequestAborted);
            }
        }
    }

    private sealed class Late(string method)
    {
        private readonly TaskCompletionSource<HttpStatusCode> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Method => method;

        /// <summary>What the server answered; the program does not know it before <see cref="LetGo"/>.</summary>
        public Task<HttpStatusCode> Answer => answer.Task;

        public void LetGo() => letGo.SetResult();

        public Task KeepAsync(HttpStatusCode status)
        {
            answer.SetResult(status);
            return letGo.Task;
        }
    }

    private sealed class At : NavigationManager
    {
        public At(Uri address) => Initialize(address.AbsoluteUri, address.AbsoluteUri);
    }

    /// <summary>No page to ask whether it is seen: the connection goes by its own schedule then.</summary>
    private sealed class NoScripts : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new JSException("There is no page.");

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
