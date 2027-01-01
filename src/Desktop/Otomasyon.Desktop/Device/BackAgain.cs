using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace Otomasyon.Desktop.Device;

/// <summary>
/// The computer woke up, or the network is there again: what was given up meanwhile is worth a try at once. Windows says so in bursts, for every adapter and every
/// address by itself; here each burst is one event.
/// </summary>
public sealed class BackAgain : IDisposable
{
    /// <summary>Long enough for a network to put itself in order, short enough for somebody who has just opened the lid.</summary>
    private static readonly TimeSpan Burst = TimeSpan.FromSeconds(2);

    private readonly ITimer end;
    private int isBurst;

    /// <param name="clock">The one of the window: the event comes where its timers call back.</param>
    public BackAgain(TimeProvider clock)
    {
        end = clock.CreateTimer(_ => End(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        SystemEvents.PowerModeChanged += OnPower;
        NetworkChange.NetworkAddressChanged += OnNetwork;
    }

    public event Action? Happened;

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPower;
        NetworkChange.NetworkAddressChanged -= OnNetwork;
        end.Dispose();
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Signal();
        }
    }

    /// <summary>
    /// Every address that comes or goes. Not the event for "a network is there", which stays silent when the cable is pulled and put back while an adapter of a
    /// virtual machine is up.
    /// </summary>
    private void OnNetwork(object? sender, EventArgs e)
    {
        if (NetworkInterface.GetIsNetworkAvailable())
        {
            Signal();
        }
    }

    /// <summary>On whatever thread Windows calls.</summary>
    private void Signal()
    {
        if (Interlocked.Exchange(ref isBurst, 1) == 0)
        {
            end.Change(Burst, Timeout.InfiniteTimeSpan);
        }
    }

    private void End()
    {
        Volatile.Write(ref isBurst, 0);
        Happened?.Invoke();
    }
}
