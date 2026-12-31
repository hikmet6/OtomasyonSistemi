using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// Adds and changes storage conditions: names unique in the company, priority 1–99, exactly one default (making another
/// one the default drops the old mark), and neither the default nor "Belirtilmemiş" can be made inactive. There is no
/// delete: a condition goods were kept in stays, it can be made inactive.
/// </summary>
internal sealed class StorageConditionWriter(InventoryDbContext db, ICompanyDirectory company)
{
    public const string DuplicateMessage = "Bu adla bir muhafaza durumu zaten var.";

    private const string StaleMessage = "Muhafaza durumu siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    /// <summary>What a save answers that lost every attempt to a deadlock.</summary>
    private const string BusyMessage = "Muhafaza durumu şu an değişiyor, tekrar deneyin.";

    public Task<WriteResult<StorageCondition>> CreateAsync(SaveStorageConditionRequest request, CancellationToken cancellationToken) =>
        StepRetry.RunAsync(db, () => CreateOnceAsync(request, cancellationToken), WriteError.Conflict(BusyMessage), cancellationToken);

    public Task<WriteResult<StorageCondition>> UpdateAsync(Guid id, SaveStorageConditionRequest request, CancellationToken cancellationToken) =>
        StepRetry.RunAsync(db, () => UpdateOnceAsync(id, request, cancellationToken), WriteError.Conflict(BusyMessage), cancellationToken);

    private async Task<WriteResult<StorageCondition>> CreateOnceAsync(SaveStorageConditionRequest request, CancellationToken cancellationToken)
    {
        if (Check(request) is { } problem)
        {
            return problem;
        }

        if (request.IsDefault && !request.IsActive)
        {
            return WriteError.Invalid("isActive", "Varsayılan durum pasif olamaz.");
        }

        var condition = new StorageCondition
        {
            Id = Guid.CreateVersion7(),
            CompanyId = await company.GetCompanyIdAsync(cancellationToken),
        };
        Apply(condition, request);
        db.StorageConditions.Add(condition);
        return await SaveAsync(condition, request.IsDefault, cancellationToken);
    }

    private async Task<WriteResult<StorageCondition>> UpdateOnceAsync(Guid id, SaveStorageConditionRequest request, CancellationToken cancellationToken)
    {
        var condition = await db.StorageConditions.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (condition is null)
        {
            return WriteError.NotFound;
        }

        if (RowVersions.IsStale(request.RowVersion, condition.RowVersion))
        {
            return WriteError.Conflict(StaleMessage);
        }

        if (Check(request) is { } problem)
        {
            return problem;
        }

        if (condition.IsUnspecified && request.IsDefault)
        {
            return WriteError.Invalid("isDefault", "Belirtilmemiş varsayılan yapılamaz.");
        }

        if (condition.IsDefault && !request.IsDefault)
        {
            return WriteError.Invalid("isDefault", "Varsayılan durumun işareti kaldırılamaz; başka bir durumu varsayılan yapın.");
        }

        if (!request.IsActive && (condition.IsUnspecified || request.IsDefault))
        {
            return WriteError.Invalid("isActive", condition.IsUnspecified ? "Belirtilmemiş pasife alınamaz." : "Varsayılan durum pasif olamaz.");
        }

        var becomesDefault = request.IsDefault && !condition.IsDefault;
        Apply(condition, request);
        return await SaveAsync(condition, becomesDefault, cancellationToken);
    }

    public static StorageConditionInfo ToInfo(StorageCondition c) => new(c.Id, c.Name, c.Priority, c.IsDefault, c.IsUnspecified, c.IsActive, c.RowVersion);

    private static WriteError? Check(SaveStorageConditionRequest request) =>
        StorageConditionRules.Check(request) is { } broken ? WriteError.Invalid(broken.Field, broken.Message) : null;

    private static void Apply(StorageCondition condition, SaveStorageConditionRequest request)
    {
        condition.Name = request.Name.Trim();
        condition.Priority = request.Priority;
        condition.IsActive = request.IsActive;
        condition.IsDefault = condition.IsDefault || request.IsDefault;
    }

    /// <summary>
    /// Saves the condition. When it becomes the default, the old default loses its mark first, in the same transaction and
    /// through the context (so its change is audited like any other), and the one-default index never sees two.
    /// </summary>
    private async Task<WriteResult<StorageCondition>> SaveAsync(StorageCondition condition, bool becomesDefault, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            if (becomesDefault)
            {
                condition.IsDefault = false;
                foreach (var old in await db.StorageConditions
                    .Where(c => c.CompanyId == condition.CompanyId && c.IsDefault && c.Id != condition.Id).ToListAsync(cancellationToken))
                {
                    old.IsDefault = false;
                }

                await db.SaveChangesAsync(cancellationToken);
                condition.IsDefault = true;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return condition;
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.ConditionNameIndex))
        {
            db.Entry(condition).State = EntityState.Detached;
            return WriteError.Invalid("name", DuplicateMessage);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, "IX_StorageConditions_Default"))
        {
            db.Entry(condition).State = EntityState.Detached;
            return WriteError.Invalid("isDefault", "Varsayılan durum aynı anda değişti; listeyi yenileyip yeniden deneyin.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // This condition, or the one that loses the default to it, was changed meanwhile.
            db.Entry(condition).State = EntityState.Detached;
            return WriteError.Conflict(StaleMessage);
        }
    }
}
