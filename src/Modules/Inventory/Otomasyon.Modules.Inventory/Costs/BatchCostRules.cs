namespace Otomasyon.Modules.Inventory.Costs;

/// <summary>
/// A batch's purchase price after the fact (T2-01, K10, owner ruling S2). Pure: who may write it, and which price stands.
/// The rules look at the price only, never at where the batch came from (a goods receipt, a quick entry, an opening import,
/// a count surplus): controller ruling (a).
/// </summary>
internal static class BatchCostRules
{
    public const string RequiredMessage = "Alış fiyatını yazın; fiyat boş bırakılamaz.";

    public const string ChangeForbiddenMessage = "Bu partinin alış fiyatı girildi; değiştirmek için yöneticiye başvurun.";

    public const string StaleMessage = "Alış fiyatı bu arada değişti; yeniden açıp tekrar deneyin.";

    public const string NoAccessMessage = "Bu partinin girdiği lokasyonda işlem yetkiniz yok.";

    public const string NotFoundMessage = "Parti bulunamadı.";

    /// <summary>A price with the number of corrections behind it (0: the price the batch came in with).</summary>
    public sealed record Cost(decimal? UnitCost, string? Currency, decimal? Rate, int Sequence);

    /// <summary>
    /// Whether the caller may write: an empty price is filled once with the cost permission (or the change permission); a
    /// price once written, filled or entered, is changed only with the change permission.
    /// </summary>
    public static bool MayWrite(bool hasCost, bool mayView, bool mayChange) => hasCost ? mayChange : mayView || mayChange;

    /// <summary>The price that stands: the correction with the highest sequence, else the batch's own.</summary>
    public static Cost Current(decimal? unitCost, string? currency, decimal? rate, IReadOnlyCollection<Cost> corrections) =>
        corrections.Count == 0 ? new Cost(unitCost, currency, rate, 0) : corrections.MaxBy(c => c.Sequence)!;
}
