using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// Opens the five special areas of a location. Idempotent and safe to run at the same time from several requests:
/// each missing area is saved on its own, and one another request saved first (the unique code index) is skipped.
/// Runs when a location is created, for every location at startup, and before a location's bins are listed, so a
/// failed hook or an older database repairs itself.
/// </summary>
internal sealed class BinAreaProvisioner(InventoryDbContext db, ICompanyDirectory company, IBranchDirectory branches) : IBranchCreatedHandler
{
    public Task HandleAsync(BranchInfo branch, CancellationToken cancellationToken) => EnsureAsync(branch.Id, cancellationToken);

    /// <summary>Opens the areas of every location that misses one.</summary>
    public async Task EnsureAllAsync(CancellationToken cancellationToken)
    {
        foreach (var branch in await branches.ListAsync(cancellationToken))
        {
            await EnsureAsync(branch.Id, cancellationToken);
        }
    }

    /// <summary>Opens the areas the location misses; does nothing when all five are there.</summary>
    public async Task EnsureAsync(Guid branchId, CancellationToken cancellationToken)
    {
        var present = await db.Bins.AsNoTracking()
            .Where(b => b.BranchId == branchId && b.Kind != BinKind.Shelf)
            .Select(b => b.Kind)
            .ToListAsync(cancellationToken);
        var missing = BinAreas.Kinds.Except(present).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        foreach (var kind in missing)
        {
            var code = BinAreas.CodeOf(kind);
            var area = new Bin
            {
                Id = Guid.CreateVersion7(),
                CompanyId = companyId,
                BranchId = branchId,
                Kind = kind,
                Code = code,
                SortKey = NaturalCode.SortKey(code),
                IsActive = true,
            };
            db.Bins.Add(area);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.BranchCodeIndex))
            {
                // Another request opened it in the meantime.
            }
            finally
            {
                db.Entry(area).State = EntityState.Detached;
            }
        }
    }
}
