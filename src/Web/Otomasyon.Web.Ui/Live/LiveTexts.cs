namespace Otomasyon.Web.Ui.Live;

/// <summary>The words of live updates (issue 17, K15, K16): Turkish; nothing at all while the connection is up.</summary>
public static class LiveTexts
{
    public const string Cut = "Canlı güncelleme kesildi; yeniden bağlanılıyor. Veriler Yenile ile okunur.";

    /// <summary>The bar over a list that changed below its first page.</summary>
    public const string ListChanged = "Liste değişti";

    public const string Refresh = "Yenile";

    /// <summary>A cut shows only after this long, so the start and a short drop do not flicker.</summary>
    public static readonly TimeSpan ShowAfter = TimeSpan.FromSeconds(8);

    public static string? StatusText(LiveConnectionState state) => state == LiveConnectionState.Connected ? null : Cut;

    /// <summary>Whether the cut mark shows: not connected for <see cref="ShowAfter"/> or longer.</summary>
    public static bool ShowsSince(LiveConnectionState state, DateTimeOffset since, DateTimeOffset now) =>
        state != LiveConnectionState.Connected && now - since >= ShowAfter;
}
