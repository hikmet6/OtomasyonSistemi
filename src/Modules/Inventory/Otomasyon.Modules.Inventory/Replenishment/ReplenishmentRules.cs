using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Inventory.Replenishment;

/// <summary>
/// A card with a min or max at a location and what the location has of it (T2-07, K3): Satılabilir, and what open transfers
/// bring. The suggestion and the min/max report both read it, so one never lists what the other says is there.
/// </summary>
internal sealed record LocationHolding(ProductLevel Level, decimal Available, decimal OnTheWay, decimal Requested)
{
    /// <summary>
    /// Eldeki. A transfer that is being prepared counts with all it asks for: what was picked for it is a part of that and is
    /// not added again.
    /// </summary>
    public decimal OnHand => Available + OnTheWay + Requested;

    public bool IsBelowMin => Level.Min is { } min && OnHand < min;

    public bool IsAboveMax => Level.Max is { } max && OnHand > max;
}

/// <summary>How much of a card to send (T2-07, K5).</summary>
internal static class ReplenishmentRules
{
    /// <summary>
    /// Fills a location below its min up to its max, or to its min without one, with no more than the sender has free. What is
    /// needed is rounded up to what the unit can carry (a level may be written finer than the unit is), what is free down.
    /// </summary>
    public static decimal Suggested(LocationHolding holding, decimal free, bool allowsFraction)
    {
        if (!holding.IsBelowMin)
        {
            return 0m;
        }

        var parts = allowsFraction ? 1000m : 1m;
        var needed = (holding.Level.Max ?? holding.Level.Min!.Value) - holding.OnHand;
        return Math.Max(0m, Math.Min(Math.Ceiling(needed * parts), Math.Floor(free * parts)) / parts);
    }
}
