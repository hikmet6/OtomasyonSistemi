namespace Otomasyon.Web.Ui.Pages.Receiving;

/// <summary>What the counts typed on a receipt line mean (T2-01, K5). The API takes them as they are sent.</summary>
public static class ReceiptCounts
{
    /// <summary>
    /// The damaged count a line is saved with: 0 when only the sound goods were typed, so nobody types a 0 on every line.
    /// With both empty the line stays not counted, and the control refuses it.
    /// </summary>
    public static decimal? Damaged(decimal? sound, decimal? damaged) =>
        damaged ?? (sound is null ? null : 0m);
}
