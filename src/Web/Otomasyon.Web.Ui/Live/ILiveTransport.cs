using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Web.Ui.Live;

/// <summary>
/// The app's live connection (issue 17, K9): the browser's SignalR adapter in Web.Client, none on a host without one. It
/// raises what the server sent and every change of state; <see cref="LiveUpdates"/> reads every screen again on each
/// reconnect, so a transport that comes back by reconnecting raises nothing more. <see cref="Resumed"/> is only for a
/// transport that comes back to the foreground without reconnecting and may have missed signals meanwhile (the SignalR
/// adapter never raises it).
/// <para>
/// Every event must reach its subscribers on the UI (renderer) thread: the screens' relevance checks and Bekleyen İşler
/// read their own state there. WASM has one thread; a desktop adapter (WPF BlazorWebView) must marshal its events to the
/// dispatcher first (review 17 platform M-6).
/// </para>
/// </summary>
public interface ILiveTransport
{
    event Action<LiveSignal>? Received;

    event Action? StateChanged;

    event Action? Resumed;

    /// <summary>False when the host has no live connection at all (the screens then read on Yenile only).</summary>
    bool IsAvailable => true;

    LiveConnectionState State { get; }

    Task StartAsync();

    Task StopAsync();
}
