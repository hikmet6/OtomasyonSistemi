using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Writes the starting reasons at startup, per scope: a scope gets its list only while the company has no reason of it, so
/// the owner's later edits are never undone and a scope a later issue adds (12's count differences, 15's reversals) still
/// reaches a company seeded before it.
/// </summary>
internal sealed class StockReasonSeeder(InventoryDbContext db, ICompanyDirectory company)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var seeded = await db.StockReasons.Where(r => r.CompanyId == companyId).Select(r => r.Scope).Distinct().ToListAsync(cancellationToken);
        foreach (var scope in StockReasonRules.Seed.GroupBy(s => s.Scope).Where(g => !seeded.Contains(g.Key)))
        {
            await SeedScopeAsync(companyId, scope.Key, [.. scope], cancellationToken);
        }
    }

    private async Task SeedScopeAsync(Guid companyId, StockReasonScope scope, IReadOnlyList<StockReasonSeed> seeds, CancellationToken cancellationToken)
    {
        var rows = seeds.Select(seed => new StockReason
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            Name = seed.Name,
            Scope = scope,
            RequiresNote = seed.RequiresNote,
            SortOrder = seed.SortOrder,
            IsActive = true,
        }).ToList();
        db.StockReasons.AddRange(rows);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.ReasonNameIndex))
        {
            // Another instance seeded this scope at the same moment; its rows stand (the save is one statement batch in
            // one transaction, so none of these rows was kept).
            foreach (var row in rows)
            {
                db.Entry(row).State = EntityState.Detached;
            }
        }
    }
}
