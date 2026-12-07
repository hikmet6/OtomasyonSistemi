using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// Whether a bin holds or ever held stock. The bin rules ask it before deactivating (stock) or deleting (stock or
/// movements) a bin; the tests of issue 09 replace it with a fake.
/// </summary>
internal interface IBinUsage
{
    Task<bool> HasStockAsync(Guid binId, CancellationToken cancellationToken = default);

    Task<bool> HasMovementsAsync(Guid binId, CancellationToken cancellationToken = default);
}

/// <summary>The answer from the stock tables (issue 10): a balance above zero, or a ledger line from or to the bin.</summary>
internal sealed class BinUsage(InventoryDbContext db) : IBinUsage
{
    public Task<bool> HasStockAsync(Guid binId, CancellationToken cancellationToken = default) =>
        db.StockQuants.AnyAsync(q => q.BinId == binId && q.Quantity > 0, cancellationToken);

    public Task<bool> HasMovementsAsync(Guid binId, CancellationToken cancellationToken = default) =>
        db.StockMovementLines.AnyAsync(l => l.FromBinId == binId || l.ToBinId == binId, cancellationToken);
}
