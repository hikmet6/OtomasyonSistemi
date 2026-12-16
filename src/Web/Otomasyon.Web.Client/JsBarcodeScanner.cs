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

    public async Task<string?> StartAsync(ElementReference video, Func<string, Task> onRead)
    {
        receiver?.Dispose();
        receiver = DotNetObjectReference.Create(new Receiver(onRead));
        return await (await ModuleAsync()).InvokeAsync<string?>("start", video, receiver);
    }

    public async Task StopAsync()
    {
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

        receiver?.Dispose();
        receiver = null;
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

    /// <summary>The JS reader's callback: each code read goes to the dialog.</summary>
    private sealed class Receiver(Func<string, Task> onRead)
    {
        [JSInvokable("OnRead")]
        public Task OnReadAsync(string text) => onRead(text);
    }
}
