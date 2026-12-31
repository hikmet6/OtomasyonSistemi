using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// What became of a product of a transfer, or of its goods in one condition. The transfer's own page and its Excel file read
/// the movements each in their own way and work the figures out here, so that both say the same.
/// </summary>
internal sealed record TransferFigures(
    decimal InOutgoing, decimal OnTheWay, decimal Sent, decimal Added, decimal Received, decimal Kept, decimal Lost)
{
    /// <summary>What was picked: what lies in Gidecekler and what left, but for goods added later, which were never picked.</summary>
    public decimal Picked => InOutgoing + Sent - Added;

    /// <summary>The figures from the movements, each with whether it left Gidecekler, and from what lies in the areas now.</summary>
    public static TransferFigures Of(
        IEnumerable<(MovementKind Kind, bool FromOutgoing, decimal Quantity)> moved, IEnumerable<(BinKind Area, decimal Quantity)> there)
    {
        var (steps, areas) = (moved.ToList(), there.ToList());
        decimal Moved(MovementKind kind) => steps.Where(m => m.Kind == kind).Sum(m => m.Quantity);
        decimal There(BinKind area) => areas.Where(q => q.Area == area).Sum(q => q.Quantity);
        return new TransferFigures(
            There(BinKind.Outgoing),
            There(BinKind.InTransit),
            Moved(MovementKind.TransferDispatch),
            steps.Where(m => IsAddedLater(m.Kind, m.FromOutgoing)).Sum(m => m.Quantity),
            Moved(MovementKind.TransferReceipt),
            Moved(MovementKind.TransferReturn),
            Moved(MovementKind.TransferLoss));
    }

    /// <summary>Goods of a vehicle that were not picked for it: reported by the receiver and added afterwards (K18).</summary>
    public static bool IsAddedLater(MovementKind kind, bool fromOutgoing) => kind == MovementKind.TransferDispatch && !fromOutgoing;

    /// <summary>
    /// The products that moved though nobody asked for them, in the order they first moved: something else than was asked for,
    /// added to the transfer afterwards, stands under it with nothing asked for (K18).
    /// </summary>
    public static IReadOnlyList<Guid> Unasked(IEnumerable<Guid> asked, IEnumerable<(Guid ProductId, DateTimeOffset At)> moved) =>
        [.. moved.OrderBy(m => m.At).Select(m => m.ProductId).Distinct().Except(asked)];
}
