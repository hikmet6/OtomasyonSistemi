namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>A quantity of one count key (product and storage condition), in base units.</summary>
internal readonly record struct CountKeyQuantity(Guid ProductId, Guid ConditionId, decimal Quantity);

/// <summary>One key compared: what the system holds on the shelf and what was counted; the difference is counted − system.</summary>
internal sealed record CountComparison(Guid ProductId, Guid ConditionId, decimal System, decimal Counted)
{
    public decimal Difference => Counted - System;

    public bool Differs => Difference != 0;
}

/// <summary>
/// The difference of a shelf count (issue 12, ADR 0010). The key is the product and its storage condition; the counted
/// piles of a key add up (one product in two piles is two lines), a key the counter did not count is zero (all of it is
/// short), a key only the counter found is a surplus. Keys that are zero on both sides give no row.
/// </summary>
internal static class CountDifference
{
    public static IReadOnlyList<CountComparison> Compute(
        IEnumerable<CountKeyQuantity> system,
        IEnumerable<CountKeyQuantity> counted,
        Func<Guid, string?>? codeOf = null,
        Func<Guid, int>? priorityOf = null)
    {
        var systemTotals = Totals(system);
        var countedTotals = Totals(counted);
        return [.. systemTotals.Keys.Union(countedTotals.Keys)
            .Select(key => new CountComparison(key.ProductId, key.ConditionId, systemTotals.GetValueOrDefault(key), countedTotals.GetValueOrDefault(key)))
            .Where(row => row.System != 0 || row.Counted != 0)
            .OrderBy(row => codeOf?.Invoke(row.ProductId) ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(row => priorityOf?.Invoke(row.ConditionId) ?? 0)
            .ThenBy(row => row.ProductId)
            .ThenBy(row => row.ConditionId)];
    }

    /// <summary>The total of every key.</summary>
    public static Dictionary<(Guid ProductId, Guid ConditionId), decimal> Totals(IEnumerable<CountKeyQuantity> rows)
    {
        var totals = new Dictionary<(Guid, Guid), decimal>();
        foreach (var row in rows)
        {
            totals[(row.ProductId, row.ConditionId)] = totals.GetValueOrDefault((row.ProductId, row.ConditionId)) + row.Quantity;
        }

        return totals;
    }
}
