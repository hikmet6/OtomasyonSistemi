using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.Modules.Reporting.Sales;

/// <summary>
/// Sums of money by currency (T2-11, D3): never converted, never added across currencies, kept exact and rounded to two
/// decimals (half away from zero) only when an output value is written.
/// </summary>
internal sealed class SaleMoney
{
    private readonly Dictionary<string, decimal> sums = new(StringComparer.Ordinal);

    public void Add(string currency, decimal amount) => sums[currency] = sums.GetValueOrDefault(currency) + amount;

    public void Add(SaleMoney? other)
    {
        foreach (var (currency, amount) in other?.sums ?? [])
        {
            Add(currency, amount);
        }
    }

    /// <summary>The rounded sum in a currency; null when nothing was sold in it (0 is a sum).</summary>
    public decimal? In(string currency) => sums.TryGetValue(currency, out var amount) ? Rounded(amount) : null;

    /// <summary>The rounded sums in the order TRY, USD, EUR.</summary>
    public IReadOnlyList<ReportAmount> Amounts() =>
        [.. sums.OrderBy(s => Rank(s.Key)).ThenBy(s => s.Key, StringComparer.Ordinal).Select(s => new ReportAmount(s.Key, Rounded(s.Value)))];

    private static decimal Rounded(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static int Rank(string currency)
    {
        for (var i = 0; i < Currencies.All.Count; i++)
        {
            if (Currencies.All[i] == currency)
            {
                return i;
            }
        }

        return Currencies.All.Count;
    }
}
