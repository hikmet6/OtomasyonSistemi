using Microsoft.AspNetCore.Components;

namespace Otomasyon.Web.Ui.Scanning;

/// <summary>What the browser offers for the camera: a secure address (HTTPS or localhost) and <c>getUserMedia</c>.</summary>
public sealed record CameraSupport(bool IsSecureContext, bool HasMediaDevices);

/// <summary>
/// The camera and image reader behind Tara (issue 16b, K10). Web.Client reads with zxing-wasm in the browser
/// (<c>JsBarcodeScanner</c>); the future desktop app brings its own.
/// </summary>
public interface IBarcodeScanner
{
    /// <summary>Whether the camera can be asked for at all.</summary>
    Task<CameraSupport> ProbeAsync();

    /// <summary>
    /// Opens the back camera into the video element and reads a few frames a second, calling back with each code read.
    /// Returns null when the camera runs, otherwise the browser's error name (<c>NotAllowedError</c>, ...). <paramref name="onLost"/>
    /// is called when a running camera goes away (another app took it, iOS ended it in the background); it is off then.
    /// </summary>
    Task<string?> StartAsync(ElementReference video, Func<string, Task> onRead, Func<Task> onLost);

    /// <summary>Stops every camera track (the camera light goes off).</summary>
    Task StopAsync();

    /// <summary>Reads the image chosen in a file input; null when it holds no readable code.</summary>
    Task<string?> DecodeImageAsync(ElementReference fileInput);
}
