using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>What the ledger says of a transfer after its goods were picked: the figures and the section "Hareketler" (K17).</summary>
internal sealed partial class TransferService
{
    /// <summary>
    /// The movements that tell what became of the goods. A picking and its way back are left out: they are the sender's work
    /// before anything left (K15).
    /// </summary>
    private static readonly MovementKind[] StepKinds =
        [MovementKind.TransferDispatch, MovementKind.TransferReceipt, MovementKind.TransferReturn, MovementKind.TransferLoss];

    /// <summary>A line of such a movement.</summary>
    private sealed record MovedGoods(
        Guid MovementId, MovementKind Kind, DateTimeOffset At, Guid? By, string? Reason, int LineNo,
        Guid ProductId, Guid ConditionId, decimal Quantity, string? FromBin, BinKind? FromBinKind, string? ToBin, BinKind? ToBinKind)
    {
        /// <summary>Goods of a vehicle that were not picked for it: reported by the receiver and added afterwards (K18).</summary>
        public bool AddedLater => Kind == MovementKind.TransferDispatch && FromBinKind != BinKind.Outgoing;
    }

    private Task<List<MovedGoods>> MovedAsync(Guid id, CancellationToken cancellationToken) => (
        from line in db.StockMovementLines.AsNoTracking()
        join movement in db.StockMovements on line.MovementId equals movement.Id
        join source in db.Bins on line.FromBinId equals source.Id
        join target in db.Bins on line.ToBinId equals target.Id into targets
        from bin in targets.DefaultIfEmpty()
        where movement.DocumentKind == DocumentKind.Transfer && movement.DocumentId == id && StepKinds.Contains(movement.Kind)
        select new MovedGoods(
            movement.Id, movement.Kind, movement.CreatedAt, movement.CreatedBy, movement.Reason, line.LineNo,
            line.ProductId, line.FromConditionId!.Value, line.Quantity, source.Code, source.Kind, bin == null ? null : bin.Code, bin == null ? null : bin.Kind))
        .ToListAsync(cancellationToken);

    /// <summary>Hareketler, the newest first; which shelf goods were put back on, or taken from afterwards, is the sender's to know (K15).</summary>
    private async Task<IReadOnlyList<TransferStep>> StepsAsync(
        IReadOnlyList<MovedGoods> moved, IReadOnlyDictionary<Guid, string> slips, IReadOnlyDictionary<Guid, ProductInfo> products, IReadOnlyDictionary<Guid, string> units,
        IReadOnlyDictionary<Guid, string> conditions, bool atSource, CancellationToken cancellationToken)
    {

        var names = await users.FindManyAsync([.. moved.Select(m => m.By).OfType<Guid>().Distinct()], cancellationToken);
        return [.. moved
            .GroupBy(m => (m.MovementId, m.Kind, m.At, m.By, m.Reason))
            .OrderByDescending(g => g.Key.At).ThenByDescending(g => g.Key.MovementId)
            .Select(g => new TransferStep(
                g.Key.Kind,
                g.Key.At,
                g.Key.By is { } by ? names.GetValueOrDefault(by)?.FullName : null,
                g.Key.Reason,
                slips.GetValueOrDefault(g.Key.MovementId),
                [.. g.OrderBy(m => m.LineNo)
                    .GroupBy(m => (m.ProductId, m.ConditionId, Place: PlaceOf(m, atSource)))
                    .Where(l => products.ContainsKey(l.Key.ProductId))
                    .Select(l => new TransferStepLine(
                        products[l.Key.ProductId].InternalCode,
                        products[l.Key.ProductId].Designation,
                        units.GetValueOrDefault(products[l.Key.ProductId].BaseUnitId) ?? string.Empty,
                        conditions.GetValueOrDefault(l.Key.ConditionId) ?? string.Empty,
                        l.Sum(m => m.Quantity),
                        l.Key.Place))]))];
    }

    private static string? PlaceOf(MovedGoods goods, bool atSource) =>
        !atSource ? null
        : goods is { Kind: MovementKind.TransferReturn, ToBin: { } bin, ToBinKind: { } kind } ? MovementTexts.Bin(bin, kind)
        : goods is { AddedLater: true, FromBin: { } shelf, FromBinKind: { } from } ? MovementTexts.Bin(shelf, from)
        : null;
}
