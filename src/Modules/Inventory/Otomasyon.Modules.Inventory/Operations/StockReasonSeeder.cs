using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Writes the starting reasons at startup, once: only while the company has none, so the owner's later edits are never
/// undone. Issues 12 and 15 seed their own scopes the same way.
/// </summary>
internal sealed class StockReasonSeeder(InventoryDbContext db, ICompanyDirectory company)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        if (await db.StockReasons.AnyAsync(r => r.CompanyId == companyId, cancellationToken))
        {
            return;
        }

        var rows = StockReasonRules.Seed.Select(seed => new StockReason
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            Name = seed.Name,
            Scope = seed.Scope,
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
            // Another instance seeded at the same moment; its rows stand.
            foreach (var row in rows)
            {
                db.Entry(row).State = EntityState.Detached;
            }
        }
    }
}
