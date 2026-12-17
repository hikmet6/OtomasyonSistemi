using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.Web.Client;

/// <summary>Tara in the browser: <c>wwwroot/js/scan.js</c> with zxing-wasm's reader build from <c>wwwroot/lib</c>.</summary>
internal sealed class JsBarcodeScanner(IJSRuntime js) : IBarcodeScanner, IAsyncDisposable
{
    private IJSObjectReference? module;
    private DotNetObjectReference<Receiver>? receiver;

    public async Task<CameraSupport> ProbeAsync()
    {
        var support = await (await ModuleAsync()).InvokeAsync<Support>("probe");
        return new CameraSupport(support.IsSecureContext, support.HasMediaDevices);
    }

    public async Task<string?> StartAsync(ElementReference video, Func<string, Task> onRead, Func<Task> onLost)
    {
        var mine = DotNetObjectReference.Create(new Receiver(onRead, onLost));
        receiver?.Dispose();
        receiver = mine;
        return await (await ModuleAsync()).InvokeAsync<string?>("start", video, mine);
    }

    public async Task StopAsync()
    {
        // Only the receiver of the camera this call stops: a start meanwhile keeps its own (review 16b platform M1).
        var mine = receiver;
        if (module is not null)
        {
            try
            {
                await module.InvokeVoidAsync("stop");
            }
            catch (JSDisconnectedException)
            {
                // The page is gone, and the camera with it.
            }
        }

        mine?.Dispose();
        if (ReferenceEquals(receiver, mine))
        {
            receiver = null;
        }
    }

    public async Task<string?> DecodeImageAsync(ElementReference fileInput) =>
        await (await ModuleAsync()).InvokeAsync<string?>("decodeFile", fileInput);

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

    private async Task<IJSObjectReference> ModuleAsync() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/scan.js");

    private sealed record Support(bool IsSecureContext, bool HasMediaDevices);

    /// <summary>The JS reader's callbacks: each code read, and a camera that went away, go to the dialog.</summary>
    private sealed class Receiver(Func<string, Task> onRead, Func<Task> onLost)
    {
        [JSInvokable("OnRead")]
        public Task OnReadAsync(string text) => onRead(text);

        [JSInvokable("OnLost")]
        public Task OnLostAsync() => onLost();
    }
}
