using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Client;

/// <summary>
/// The browser's live connection (issue 17, K10): <see cref="SignalRLiveTransport"/> to <c>/api/live</c> with the same cookies and, as long
/// as it is in use, the same session handling as every API call, told by the page (<c>wwwroot/js/live.js</c>) when it is back in the
/// foreground.
/// </summary>
internal sealed class BrowserLiveTransport(IServiceProvider services, NavigationManager navigation, IJSRuntime js) : ILiveTransport, IAsyncDisposable
{
    private readonly SignalRLiveTransport live = new(
        new Uri(new Uri(navigation.BaseUri), LiveWire.Path.TrimStart('/')),
        (options, inUse) => options.HttpMessageHandlerFactory =
            inner => new SessionExpiryHandler(services.GetRequiredService<ISessionEndListener>, inUse) { InnerHandler = inner });

    private bool started;
    private IJSObjectReference? module;
    private DotNetObjectReference<Visibility>? visibility;

    public event Action<LiveSignal>? Received
    {
        add => live.Received += value;
        remove => live.Received -= value;
    }

    public event Action? StateChanged
    {
        add => live.StateChanged += value;
        remove => live.StateChanged -= value;
    }

    public event Action? Resumed
    {
        add => live.Resumed += value;
        remove => live.Resumed -= value;
    }

    public LiveConnectionState State => live.State;

    public async Task StartAsync()
    {
        if (started)
        {
            return;
        }

        started = true;
        await live.StartAsync();
        await WatchAsync();
    }

    public async Task StopAsync()
    {
        started = false;
        // Disconnected at once; the closing of the connection need not wait for the page, nor the page for it.
        var stopping = live.StopAsync();
        await UnwatchAsync();
        await stopping;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        if (module is not null)
        {
            try
            {
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // Nothing left to release.
            }
        }
    }

    private async Task WatchAsync()
    {
        try
        {
            module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/live.js");
            visibility ??= DotNetObjectReference.Create(new Visibility(live));
            await module.InvokeVoidAsync("watch", visibility);
        }
        catch (JSException)
        {
            // Without the page's visibility the app still reconnects on its own schedule.
        }
    }

    private async Task UnwatchAsync()
    {
        // Let go of the callback before the await: a Start right after this Stop makes a new one, which this must not
        // dispose (review 17 platform M-2).
        var watched = visibility;
        visibility = null;
        if (module is not null)
        {
            try
            {
                await module.InvokeVoidAsync("unwatch");
            }
            catch (Exception exception) when (exception is JSException or JSDisconnectedException)
            {
                // The page is gone.
            }
        }

        watched?.Dispose();
    }

    /// <summary>The page's visibility callback (<c>live.js</c>).</summary>
    private sealed class Visibility(SignalRLiveTransport live)
    {
        [JSInvokable("OnVisible")]
        public Task OnVisibleAsync(double hiddenMilliseconds) => live.BackInForegroundAsync(TimeSpan.FromMilliseconds(hiddenMilliseconds));
    }
}
