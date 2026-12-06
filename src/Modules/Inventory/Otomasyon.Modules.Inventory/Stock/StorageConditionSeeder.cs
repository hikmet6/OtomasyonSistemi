using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// Writes the seven starting storage conditions at startup, once: only while the company has none, so the owner's later
/// renames, re-orders and additions are never undone.
/// </summary>
internal sealed class StorageConditionSeeder(InventoryDbContext db, ICompanyDirectory company)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        if (await db.StorageConditions.AnyAsync(c => c.CompanyId == companyId, cancellationToken))
        {
            return;
        }

        var rows = StorageConditionRules.Seed.Select(seed => new StorageCondition
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            Name = seed.Name,
            Priority = seed.Priority,
            IsDefault = seed.IsDefault,
            IsUnspecified = seed.IsUnspecified,
            IsActive = true,
        }).ToList();
        db.StorageConditions.AddRange(rows);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.ConditionNameIndex))
        {
            // Another instance seeded at the same moment; its rows stand.
            foreach (var row in rows)
            {
                db.Entry(row).State = EntityState.Detached;
            }
        }
    }
}
