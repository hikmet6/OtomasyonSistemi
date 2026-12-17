using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Web.Ui.Live;

/// <summary>
/// The app's live connection (issue 17, K9): the browser's SignalR adapter in Web.Client, none on a host without one. It
/// raises what the server sent, every change of state, and <see cref="Resumed"/> when the app comes back to the foreground.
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
