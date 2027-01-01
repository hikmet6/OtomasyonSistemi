using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>A live connection to no server: the test says what arrives on it, and on which thread.</summary>
internal sealed class FakeLine(DesktopSession? session = null) : ILiveConnection
{
    public event Action<LiveSignal>? Received;

    public event Action? StateChanged;

    public event Action? Resumed
    {
        add { }
        remove { }
    }

    public LiveConnectionState State { get; private set; } = LiveConnectionState.Disconnected;

    /// <summary>In whose name it was opened, where the test has sessions.</summary>
    public DesktopSession? Session => session;

    public bool Stopped { get; private set; }

    /// <summary>How long it was told each time that the computer was away.</summary>
    public List<TimeSpan> Away { get; } = [];

    public Task StartAsync()
    {
        Become(LiveConnectionState.Connecting);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        Stopped = true;
        Become(LiveConnectionState.Disconnected);
        return Task.CompletedTask;
    }

    public Task BackInForegroundAsync(TimeSpan hidden)
    {
        Away.Add(hidden);
        return Task.CompletedTask;
    }

    public void Become(LiveConnectionState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public void Send(LiveSignal signal) => Received?.Invoke(signal);
}
