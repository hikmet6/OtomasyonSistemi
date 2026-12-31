using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Adds and changes reasons (Tanımlar › Gerekçeler): names unique per company and scope regardless of case and Turkish
/// letters. There is no delete; a reason is made inactive, and the ledger keeps the text it recorded.
/// </summary>
internal sealed class StockReasonWriter(InventoryDbContext db, ICompanyDirectory company)
{
    public const string DuplicateMessage = "Bu kapsamda bu adla bir gerekçe zaten var.";

    private const string StaleMessage = "Gerekçe siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    public const string ScopeFixedMessage = "Gerekçenin kapsamı sonradan değiştirilemez; yeni bir gerekçe ekleyin.";

    public async Task<WriteResult<StockReason>> CreateAsync(SaveStockReasonRequest request, CancellationToken cancellationToken)
    {
        if (StockReasonRules.Check(request) is { } problem)
        {
            return WriteError.Invalid(problem.Field, problem.Message);
        }

        var reason = new StockReason { Id = Guid.CreateVersion7(), CompanyId = await company.GetCompanyIdAsync(cancellationToken) };
        Apply(reason, request);
        db.StockReasons.Add(reason);
        return await SaveAsync(reason, cancellationToken);
    }

    public async Task<WriteResult<StockReason>> UpdateAsync(Guid id, SaveStockReasonRequest request, CancellationToken cancellationToken)
    {
        var reason = await db.StockReasons.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reason is null)
        {
            return WriteError.NotFound;
        }

        if (RowVersions.IsStale(request.RowVersion, reason.RowVersion))
        {
            return WriteError.Conflict(StaleMessage);
        }

        if (StockReasonRules.Check(request) is { } problem)
        {
            return WriteError.Invalid(problem.Field, problem.Message);
        }

        // The scope says which form offers the reason; moving it would make a Fire reason an adjustment one (review 11, N7).
        if (request.Scope != reason.Scope)
        {
            return WriteError.Invalid("scope", ScopeFixedMessage);
        }

        Apply(reason, request);
        return await SaveAsync(reason, cancellationToken);
    }

    public static StockReasonInfo ToInfo(StockReason reason) =>
        new(reason.Id, reason.Name, reason.Scope, reason.RequiresNote, reason.SortOrder, reason.IsActive, reason.RowVersion);

    private static void Apply(StockReason reason, SaveStockReasonRequest request)
    {
        reason.Name = request.Name.Trim();
        reason.Scope = request.Scope;
        reason.RequiresNote = request.RequiresNote;
        reason.SortOrder = request.SortOrder;
        reason.IsActive = request.IsActive;
    }

    private async Task<WriteResult<StockReason>> SaveAsync(StockReason reason, CancellationToken cancellationToken)
    {
        if (await db.StockReasons.AnyAsync(
            r => r.Id != reason.Id && r.CompanyId == reason.CompanyId && r.Scope == reason.Scope && r.SearchKey == reason.SearchKey, cancellationToken))
        {
            return WriteError.Invalid("name", DuplicateMessage);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return reason;
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.ReasonNameIndex))
        {
            return WriteError.Invalid("name", DuplicateMessage);
        }
        catch (DbUpdateConcurrencyException)
        {
            return WriteError.Conflict(StaleMessage);
        }
    }
}
