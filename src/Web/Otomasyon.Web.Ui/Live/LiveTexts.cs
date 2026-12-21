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

    /// <summary>Hızlı İşlem: the chosen row changed or went away on another device while the user was on it.</summary>
    public const string RowChanged = "Seçili satır başka bir cihazda değişti; kayıt yine sunucuda doğrulanır.";

    public static string? StatusText(LiveConnectionState state) => state == LiveConnectionState.Connected ? null : Cut;

    /// <summary>Whether the cut mark shows: not connected for <see cref="ShowAfter"/> or longer.</summary>
    public static bool ShowsSince(LiveConnectionState state, DateTimeOffset since, DateTimeOffset now) =>
        state != LiveConnectionState.Connected && now - since >= ShowAfter;

    /// <summary>
    /// How long until the cut mark shows: null when it already shows or the connection is up. A mark drawn in the middle
    /// of a cut waits only for what is left (review 17 platform M-4).
    /// </summary>
    public static TimeSpan? UntilShown(LiveConnectionState state, DateTimeOffset since, DateTimeOffset now) =>
        state == LiveConnectionState.Connected || now - since >= ShowAfter ? null : ShowAfter - (now - since);
}
