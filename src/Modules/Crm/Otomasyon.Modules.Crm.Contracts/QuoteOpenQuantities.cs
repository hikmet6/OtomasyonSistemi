namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>What the open quantity needs of a line of a revision.</summary>
/// <param name="MainLineId">Null on a main line.</param>
public sealed record QuoteLineQuantity(Guid LineId, Guid? MainLineId, decimal Quantity);

/// <summary>What an order took of a line, main or alternative, in the line's unit.</summary>
public sealed record QuoteOrderedQuantity(Guid LineId, decimal Quantity);

/// <summary>The open quantity (Açık miktar) of a quote's lines (ADR 0030): this is the only place that counts it.</summary>
public static class QuoteOpenQuantities
{
    /// <summary>
    /// Per main line, its quantity less what was ordered of it or of any of its alternatives; never below zero. What was ordered of
    /// a line that is not among <paramref name="lines"/> counts for nothing.
    /// </summary>
    public static IReadOnlyDictionary<Guid, decimal> Of(IReadOnlyCollection<QuoteLineQuantity> lines, IEnumerable<QuoteOrderedQuantity> ordered)
    {
        var groups = lines.ToDictionary(l => l.LineId, l => l.MainLineId ?? l.LineId);
        var open = lines.Where(l => l.MainLineId is null).ToDictionary(l => l.LineId, l => l.Quantity);
        foreach (var order in ordered)
        {
            if (groups.TryGetValue(order.LineId, out var main))
            {
                open[main] = Math.Max(0m, open[main] - order.Quantity);
            }
        }

        return open;
    }
}
