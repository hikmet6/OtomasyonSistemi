using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>The rows of the detailed Excel file of the transfers.</summary>
internal sealed partial class TransferService
{
    /// <summary>A product of a transfer with its figures; <see cref="Picked"/> is null for who does not see the sender (K15).</summary>
    internal sealed record FileLine(
        TransferItem Transfer, string InternalCode, string Designation, string BaseUnitName, decimal Quantity,
        decimal? Picked, decimal Sent, decimal Received, decimal Kept, decimal Lost, decimal OnTheWay, decimal Added);

    /// <summary>
    /// The products of a page of the list, with the figures of the transfer's own page, in a fixed number of queries; and how
    /// many transfers the page held.
    /// </summary>
    public async Task<((int Transfers, IReadOnlyList<FileLine> Lines)? Value, OperationProblem? Problem)> FileLinesAsync(Filter filter, CancellationToken cancellationToken)
    {
        var (page, problem) = await ListAsync(filter, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var ids = page!.Items.Select(t => t.Id).ToList();
        var moved = await (
            from line in db.StockMovementLines.AsNoTracking()
            join movement in db.StockMovements on line.MovementId equals movement.Id
            join source in db.Bins on line.FromBinId equals source.Id
            where movement.DocumentKind == DocumentKind.Transfer && ids.Contains(movement.DocumentId) && StepKinds.Contains(movement.Kind)
            group new { line.Quantity, movement.CreatedAt } by new { movement.DocumentId, line.ProductId, movement.Kind, Picked = source.Kind == BinKind.Outgoing } into g
            select new { g.Key.DocumentId, g.Key.ProductId, g.Key.Kind, g.Key.Picked, At = g.Min(l => l.CreatedAt), Quantity = g.Sum(l => l.Quantity) })
            .ToListAsync(cancellationToken);
        var there = await db.StockQuants.AsNoTracking()
            .Where(q => q.DocumentKind == DocumentKind.Transfer && ids.Contains(q.DocumentId) && q.Quantity > 0)
            .GroupBy(q => new { q.DocumentId, q.ProductId, q.BinKind })
            .Select(g => new { g.Key.DocumentId, g.Key.ProductId, g.Key.BinKind, Quantity = g.Sum(q => q.Quantity) })
            .ToListAsync(cancellationToken);
        var asked = (await db.TransferLines.AsNoTracking().Where(l => ids.Contains(l.TransferId)).OrderBy(l => l.LineNo)
            .Select(l => new { l.TransferId, l.ProductId, l.Quantity }).ToListAsync(cancellationToken)).ToLookup(l => l.TransferId, l => new Wanted(l.ProductId, l.Quantity));
        var products = await catalog.FindManyAsync([.. asked.SelectMany(a => a).Select(a => a.ProductId).Union(moved.Select(m => m.ProductId))], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToHashSet();
        var (movedOf, thereOf) = (moved.ToLookup(m => (m.DocumentId, m.ProductId)), there.ToLookup(q => (q.DocumentId, q.ProductId, q.BinKind)));

        var rows = new List<FileLine>();
        foreach (var transfer in page.Items)
        {
            // Goods added afterwards that nobody asked for follow with nothing asked for, as on the page.
            var lines = asked[transfer.Id].ToList();
            lines.AddRange(moved.Where(m => m.DocumentId == transfer.Id).OrderBy(m => m.At).Select(m => m.ProductId).Distinct()
                .Except(lines.Select(l => l.ProductId)).ToList().Select(p => new Wanted(p, 0)));
            foreach (var line in lines)
            {
                var steps = movedOf[(transfer.Id, line.ProductId)].ToList();
                decimal Moved(MovementKind kind) => steps.Where(m => m.Kind == kind).Sum(m => m.Quantity);
                decimal There(BinKind area) => thereOf[(transfer.Id, line.ProductId, area)].Sum(q => q.Quantity);
                var product = products.GetValueOrDefault(line.ProductId);
                var (sent, added) = (Moved(MovementKind.TransferDispatch), steps.Where(m => m.Kind == MovementKind.TransferDispatch && !m.Picked).Sum(m => m.Quantity));
                rows.Add(new FileLine(
                    transfer,
                    product?.InternalCode ?? string.Empty,
                    product?.Designation ?? string.Empty,
                    product is null ? string.Empty : units.GetValueOrDefault(product.BaseUnitId) ?? string.Empty,
                    line.Quantity,
                    visible.Contains(transfer.SourceBranchId) ? There(BinKind.Outgoing) + sent - added : null,
                    sent,
                    Moved(MovementKind.TransferReceipt),
                    Moved(MovementKind.TransferReturn),
                    Moved(MovementKind.TransferLoss),
                    There(BinKind.InTransit),
                    added));
            }
        }

        return ((page.Items.Count, rows), null);
    }
}
