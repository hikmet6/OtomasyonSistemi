using Microsoft.AspNetCore.Components;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.Desktop.Device;

/// <summary>The desktop app reads with no camera: the scan window says that there is none and offers "Elle yaz", where a hand reader types too.</summary>
internal sealed class NoCamera : IBarcodeScanner
{
    public Task<CameraSupport> ProbeAsync() => Task.FromResult(new CameraSupport(IsSecureContext: true, HasMediaDevices: false));

    public Task<string?> StartAsync(ElementReference video, Func<string, Task> onRead, Func<Task> onLost) => Task.FromResult<string?>("NotFoundError");

    public Task StopAsync() => Task.CompletedTask;

    public Task<string?> DecodeImageAsync(ElementReference fileInput) => Task.FromResult<string?>(null);
}
