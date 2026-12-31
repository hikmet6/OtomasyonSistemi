using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// Reads bins as <see cref="BinInfo"/>, with their location's code; no access check (the endpoints do that). A question
/// about a special area first fills in the location's missing areas (the same idempotent repair as the Raflar list), so
/// stock (10) and Raf Sorgula (08) never miss an area because a location's creation hook failed.
/// </summary>
internal sealed class BinDirectory(
    InventoryDbContext db, IBranchDirectory branches, BinAreaProvisioner areas, IOptionsMonitor<CountLockOptions> countLock) : IBinDirectory
{
    public async Task<BinInfo?> FindAsync(Guid binId, CancellationToken cancellationToken = default)
    {
        var bin = await db.Bins.AsNoTracking().SingleOrDefaultAsync(b => b.Id == binId, cancellationToken);
        if (bin is null)
        {
            return null;
        }

        var branch = await branches.FindAsync(bin.BranchId, cancellationToken);
        return branch is null ? null : ToInfo(bin, branch);
    }

    public async Task<BinInfo?> FindByCodeAsync(string branchCode, string binCode, CancellationToken cancellationToken = default)
    {
        var branchKey = CodeNormalizer.UpperTrimmed(branchCode);
        var binKey = CodeNormalizer.UpperTrimmed(binCode);
        var branch = (await branches.ListAsync(cancellationToken)).SingleOrDefault(b => b.Code == branchKey);
        if (branch is null)
        {
            return null;
        }

        var bin = await db.Bins.AsNoTracking().SingleOrDefaultAsync(b => b.BranchId == branch.Id && b.Code == binKey, cancellationToken);
        if (bin is null && BinAreas.Kinds.Any(kind => BinAreas.CodeOf(kind) == binKey))
        {
            await areas.EnsureAsync(branch.Id, cancellationToken);
            bin = await db.Bins.AsNoTracking().SingleOrDefaultAsync(b => b.BranchId == branch.Id && b.Code == binKey, cancellationToken);
        }

        return bin is null ? null : ToInfo(bin, branch);
    }

    public async Task<IReadOnlyList<BinInfo>> ListAsync(
        Guid branchId, IReadOnlyCollection<BinKind>? kinds = null, bool includeInactive = true, CancellationToken cancellationToken = default)
    {
        var branch = await branches.FindAsync(branchId, cancellationToken);
        if (branch is null)
        {
            return [];
        }

        if (kinds is not { Count: > 0 } || kinds.Any(BinAreas.IsArea))
        {
            await areas.EnsureAsync(branchId, cancellationToken);
        }

        var query = db.Bins.AsNoTracking().Where(b => b.BranchId == branchId);
        if (kinds is { Count: > 0 })
        {
            query = query.Where(b => kinds.Contains(b.Kind));
        }

        if (!includeInactive)
        {
            query = query.Where(b => b.IsActive);
        }

        return [.. (await Ordered(query).ToListAsync(cancellationToken)).Select(b => ToInfo(b, branch))];
    }

    /// <summary>Special areas first (in kind order), then shelves by natural code order.</summary>
    internal static IQueryable<Bin> Ordered(IQueryable<Bin> bins) =>
        bins.OrderBy(b => b.Kind == BinKind.Shelf ? 1 : 0).ThenBy(b => b.Kind).ThenBy(b => b.SortKey).ThenBy(b => b.Code);

    /// <summary>
    /// The bin as the screens see it. <see cref="BinInfo.EntryLocked"/> follows the count lock setting, so the "Sayımda"
    /// hints say what is really locked without a call that needs Counts.View (re-review 12, m-1).
    /// </summary>
    internal BinInfo ToInfo(Bin bin, BranchInfo branch) =>
        new(bin.Id, bin.BranchId, branch.Code, bin.Kind, bin.Code, bin.Note, bin.IsActive,
            Enabled: bin.Kind != BinKind.Reserved || branch.HasReservedArea,
            CountLocked: bin.CountLockId is not null,
            EntryLocked: bin.CountLockId is not null && countLock.CurrentValue.BlocksEntry,
            RowVersion: bin.RowVersion);
}
