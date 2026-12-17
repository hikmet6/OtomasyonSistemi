namespace Otomasyon.SharedKernel.Live;

/// <summary>
/// Where a module says what changed (issue 17, K1). The host sends it to the live connections that may see it, merged
/// and paced; a module never knows about the hub. Never throws and never waits: call it after the write committed.
/// </summary>
public interface ILiveSignals
{
    void Publish(LiveSignal signal, LivePace pace = LivePace.Normal);
}

/// <summary>Nobody listens: hosts without live updates, and module tests.</summary>
public sealed class NullLiveSignals : ILiveSignals
{
    public static readonly NullLiveSignals Instance = new();

    public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
    {
    }
}
