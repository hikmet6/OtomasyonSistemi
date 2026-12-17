namespace Otomasyon.SharedKernel.Live;

/// <summary>The fixed names of the live channel (issue 17, K2), shared by the hub and every client.</summary>
public static class LiveWire
{
    /// <summary>The hub's address, under <c>/api</c> so the session, the service worker's exemption and the 404 fallback apply.</summary>
    public const string Path = "/api/live";

    /// <summary>The one method the server calls on a client, with a <see cref="LiveSignal"/>.</summary>
    public const string ChangedMethod = "changed";

    /// <summary>The most ids of one kind a signal names; more make it wide.</summary>
    public const int MaxIds = 50;
}
