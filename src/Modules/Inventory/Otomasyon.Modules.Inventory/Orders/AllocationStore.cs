using System.Data;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>
/// The allocation rows of products at a location, for the posting engine and the order operations alike (T2-03, K9). Whoever
/// may lower Raf + Gelenler or changes an allocation holds the row first, so under the lock the stock and the allocation read
/// here can only be changed by this transaction (others may still add stock).
/// <para>
/// The one lock order everywhere (T2-03, K9; T2-08, K6), each step only after the ones before it:
/// (1) these rows, all of them at once, by location and then by product; (2) shelves; (3) batches; (4) balances;
/// (5) the header of a transfer and its lines; (6) the header of an order and its lines, several in id order;
/// (7) the pick list; (8) the movement; (9) the row of a distribution list with its rows, one list at a time and always last
/// (T2-09, <c>DistributionListCloser</c>). An operation that needs only some of them skips the others and never goes back.
/// A row that a transaction itself opened (a new transfer) is no lock anybody can wait for in the wrong order. A posting that
/// cuts the allocations of others takes the headers of all their orders before its document step (StockPosting.LockHeadersAsync);
/// the lines of a transfer it cuts need no header, for whoever writes what a line has allocated holds its row of (1).
/// </para>
/// </summary>
internal static class AllocationStore
{
    private const int ChunkSize = 200;

    /// <summary>
    /// Locks rows of several locations at once (T2-08, K6), location by location in id order, whichever is the order's and
    /// whichever the sender's.
    /// </summary>
    public static async Task<HashSet<(Guid BranchId, Guid ProductId)>> LockAsync(
        InventoryDbContext db, IEnumerable<(Guid BranchId, Guid ProductId)> rows, CancellationToken cancellationToken)
    {
        var wanted = rows.ToHashSet();
        foreach (var branch in wanted.GroupBy(r => r.BranchId).OrderBy(g => g.Key))
        {
            await LockAsync(db, branch.Key, branch.Select(r => r.ProductId), cancellationToken);
        }

        return wanted;
    }

    /// <summary>
    /// Locks the rows until the transaction ends, opening missing ones at zero, and returns what is allocated of each product.
    /// Two transactions opening the same row: the second waits for the first and then finds it. For one location only: a
    /// transaction that needs two takes them together.
    /// </summary>
    public static async Task<Dictionary<Guid, decimal>> LockAsync(
        InventoryDbContext db, Guid branchId, IEnumerable<Guid> productIds, CancellationToken cancellationToken)
    {
        var ids = productIds.Distinct().Order().ToArray();
        var allocated = new Dictionary<Guid, decimal>(ids.Length);
        foreach (var chunk in ids.Chunk(ChunkSize))
        {
            var sql = new StringBuilder();
            for (var i = 0; i < chunk.Length; i++)
            {
                sql.Append("UPDATE inventory.ProductAllocations SET Quantity = Quantity WHERE ProductId = @p").Append(i).Append(" AND BranchId = @b; ")
                    .Append("IF @@ROWCOUNT = 0 INSERT INTO inventory.ProductAllocations (ProductId, BranchId, Quantity) VALUES (@p").Append(i).Append(", @b, 0); ");
            }

            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await db.Database.ExecuteSqlRawAsync(
                        sql.ToString(),
                        [
                            new SqlParameter("@b", SqlDbType.UniqueIdentifier) { Value = branchId },
                            .. chunk.Select((id, i) => new SqlParameter($"@p{i}", SqlDbType.UniqueIdentifier) { Value = id }),
                        ],
                        cancellationToken);
                    break;
                }
                catch (SqlException exception) when (SqlErrors.IsUniqueViolation(exception) && attempt < chunk.Length)
                {
                    // A concurrent transaction opened a row of the chunk first and committed: it is there now.
                }
            }

            foreach (var row in await db.ProductAllocations.AsNoTracking()
                .Where(a => a.BranchId == branchId && chunk.Contains(a.ProductId)).ToListAsync(cancellationToken))
            {
                allocated[row.ProductId] = row.Quantity;
            }
        }

        return allocated;
    }

    /// <summary>Raf + Gelenler of the products at the location, as this transaction sees it; a product with none is at zero.</summary>
    public static async Task<Dictionary<Guid, decimal>> StockAsync(
        InventoryDbContext db, Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var stock = productIds.Distinct().ToDictionary(id => id, _ => 0m);
        foreach (var chunk in stock.Keys.ToArray().Chunk(1000))
        {
            foreach (var row in await db.StockQuants.AsNoTracking()
                .Where(q => chunk.Contains(q.ProductId) && q.BranchId == branchId && q.Quantity > 0
                    && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming))
                .GroupBy(q => q.ProductId)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(q => q.Quantity) })
                .ToListAsync(cancellationToken))
            {
                stock[row.ProductId] = row.Quantity;
            }
        }

        return stock;
    }

    /// <summary>What is allocated of the products at the location, as this transaction sees it; a product without a row is at zero.</summary>
    public static async Task<Dictionary<Guid, decimal>> ReadAsync(
        InventoryDbContext db, Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var allocated = productIds.Distinct().ToDictionary(id => id, _ => 0m);
        foreach (var chunk in allocated.Keys.ToArray().Chunk(1000))
        {
            foreach (var row in await db.ProductAllocations.AsNoTracking()
                .Where(a => a.BranchId == branchId && chunk.Contains(a.ProductId)).ToListAsync(cancellationToken))
            {
                allocated[row.ProductId] = row.Quantity;
            }
        }

        return allocated;
    }

    /// <summary>Changes a product's total; its row is locked by this transaction, and the check constraint keeps it from going below zero.</summary>
    public static async Task AddAsync(InventoryDbContext db, Guid branchId, Guid productId, decimal change, CancellationToken cancellationToken)
    {
        if (change != 0)
        {
            await db.ProductAllocations.Where(a => a.ProductId == productId && a.BranchId == branchId)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Quantity, a => a.Quantity + change), cancellationToken);
        }
    }

    /// <summary>
    /// The order's header locked until the transaction ends, as last committed; null when there is none. Taken after the
    /// allocation rows, never before them.
    /// </summary>
    public static Task<CustomerOrder?> LockOrderAsync(InventoryDbContext db, Guid orderId, CancellationToken cancellationToken) =>
        db.CustomerOrders
            .FromSql($"SELECT * FROM inventory.Reservations WITH (UPDLOCK, ROWLOCK) WHERE Id = {orderId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
}
