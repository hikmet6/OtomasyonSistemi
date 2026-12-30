using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Reporting.Purchasing;

/// <summary>
/// The arithmetic of Alım Önerisi (T2-12). A month is 30 days. An average is taken over the days the sales history really
/// has, but never over fewer than a month: a card that sold once this week would otherwise look like a fast one.
/// </summary>
internal static class PurchaseRules
{
    public const int MonthDays = 30;

    /// <summary>The days of the period that have a history: from the first sale to today, both counted; 0 when nothing was ever sold.</summary>
    public static int DataDays(int period, DateOnly? firstSale, DateOnly today) =>
        firstSale is { } first ? Math.Clamp(today.DayNumber - first.DayNumber + 1, 0, period) : 0;

    /// <summary>The average sales of a month, for people to read: three decimals. The suggestion is not worked out from it.</summary>
    public static decimal Monthly(decimal sales, int dataDays) =>
        Math.Round(sales * MonthDays / Divisor(dataDays), 3, MidpointRounding.AwayFromZero);

    /// <summary>
    /// What to buy: the average month times the months to keep, and what customers wait for, less what the business has. It is
    /// divided once and last, so that an exact number stays one, and rounded up to what the unit can be bought in.
    /// </summary>
    public static decimal Suggestion(decimal sales, int dataDays, int targetMonths, decimal waiting, decimal onHand, bool allowsFraction)
    {
        var need = (sales * MonthDays * targetMonths / Divisor(dataDays)) + waiting - onHand;
        return need <= 0 ? 0 : allowsFraction ? Math.Ceiling(need * 1000) / 1000 : Math.Ceiling(need);
    }

    /// <summary>
    /// The months to keep of cards that are each other's equivalents: the most any active one of them asks for, so that the
    /// answer does not depend on their order and errs on the side of having the goods.
    /// </summary>
    public static int TargetMonths(IEnumerable<(Guid CategoryId, bool IsActive)> cards, IReadOnlyDictionary<Guid, (Guid? ParentId, int? Own)> categories) =>
        cards.Where(c => c.IsActive).Select(c => CategoryTargetMonths.Of(c.CategoryId, categories)).Max();

    private static int Divisor(int dataDays) => Math.Max(MonthDays, dataDays);
}
