using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Web.Ui.Live;

/// <summary>No live connection (a host without one, such as the desktop app until its adapter comes): the app works without.</summary>
public sealed class NullLiveTransport : ILiveTransport
{
    public event Action<LiveSignal>? Received
    {
        add { }
        remove { }
    }

    public event Action? StateChanged
    {
        add { }
        remove { }
    }

    public event Action? Resumed
    {
        add { }
        remove { }
    }

    public bool IsAvailable => false;

    public LiveConnectionState State => LiveConnectionState.Disconnected;

    public Task StartAsync() => Task.CompletedTask;

    public Task StopAsync() => Task.CompletedTask;
}
