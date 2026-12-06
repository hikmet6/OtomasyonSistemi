using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// Opens, changes and deletes shelf bins: the one place the bin rules live (code rules, one code per location,
/// special areas untouchable, stock blocking deactivation and history blocking deletion). Access to the location is
/// the caller's check.
/// </summary>
internal sealed class BinWriter(InventoryDbContext db, ICompanyDirectory company, IBranchDirectory branches, IBinUsage usage)
{
    public const string DuplicateMessage = "Bu lokasyonda bu kodlu bir raf zaten var.";

    public const string DuplicateInactiveMessage =
        "Bu lokasyonda bu kodlu pasif bir raf var; yenisini açmak yerine onu aktifleştirin.";

    public const string AreaMessage = "Özel alanlar değiştirilemez ve silinemez.";

    public async Task<WriteResult<Bin>> CreateAsync(Guid branchId, CreateBinRequest request, CancellationToken cancellationToken)
    {
        if (!await branches.ExistsAsync(branchId, cancellationToken))
        {
            return WriteError.NotFound;
        }

        if (!BinCodeRules.TryNormalize(request.Code, out var code, out var message))
        {
            return WriteError.Invalid("code", message!);
        }

        if (!BinRules.TryNote(request.Note, out var note))
        {
            return WriteError.Invalid("note", BinRules.NoteMessage);
        }

        if (await DuplicateAsync(branchId, code, null, cancellationToken) is { } duplicate)
        {
            return duplicate;
        }

        var bin = new Bin
        {
            Id = Guid.CreateVersion7(),
            CompanyId = await company.GetCompanyIdAsync(cancellationToken),
            BranchId = branchId,
            Kind = BinKind.Shelf,
            Code = code,
            SortKey = NaturalCode.SortKey(code),
            Note = note,
            IsActive = true,
        };
        db.Bins.Add(bin);
        return await SaveAsync(bin, cancellationToken);
    }

    public async Task<WriteResult<Bin>> UpdateAsync(Guid id, UpdateBinRequest request, CancellationToken cancellationToken)
    {
        var bin = await db.Bins.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (bin is null)
        {
            return WriteError.NotFound;
        }

        if (BinAreas.IsArea(bin.Kind))
        {
            return WriteError.Invalid("kind", AreaMessage);
        }

        if (!BinCodeRules.TryNormalize(request.Code, out var code, out var message))
        {
            return WriteError.Invalid("code", message!);
        }

        if (!BinRules.TryNote(request.Note, out var note))
        {
            return WriteError.Invalid("note", BinRules.NoteMessage);
        }

        if (code != bin.Code && await DuplicateAsync(bin.BranchId, code, bin.Id, cancellationToken) is { } duplicate)
        {
            return duplicate;
        }

        if (bin.IsActive && !request.IsActive && await usage.HasStockAsync(bin.Id, cancellationToken))
        {
            return WriteError.Invalid("isActive", "Rafta stok var; önce stoğu başka rafa taşıyın.");
        }

        bin.Code = code;
        bin.SortKey = NaturalCode.SortKey(code);
        bin.Note = note;
        bin.IsActive = request.IsActive;
        return await SaveAsync(bin, cancellationToken);
    }

    /// <summary>Deletes an empty shelf bin that never held stock; null when it is gone.</summary>
    public async Task<WriteError?> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var bin = await db.Bins.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (bin is null)
        {
            return WriteError.NotFound;
        }

        if (BinAreas.IsArea(bin.Kind))
        {
            return WriteError.Invalid("bin", AreaMessage);
        }

        if (await usage.HasStockAsync(bin.Id, cancellationToken) || await usage.HasMovementsAsync(bin.Id, cancellationToken))
        {
            return WriteError.Invalid("bin", "Bu rafın stok geçmişi var; silinemez, pasife alınabilir.");
        }

        db.Bins.Remove(bin);
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    private async Task<WriteError?> DuplicateAsync(Guid branchId, string code, Guid? except, CancellationToken cancellationToken)
    {
        var existing = await db.Bins.AsNoTracking()
            .Where(b => b.BranchId == branchId && b.Code == code && b.Id != except)
            .Select(b => new { b.IsActive, b.Kind })
            .SingleOrDefaultAsync(cancellationToken);
        return existing is null
            ? null
            : WriteError.Invalid("code", existing.Kind == BinKind.Shelf && !existing.IsActive ? DuplicateInactiveMessage : DuplicateMessage);
    }

    private async Task<WriteResult<Bin>> SaveAsync(Bin bin, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return bin;
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.BranchCodeIndex))
        {
            // Another request took the code between the check above and the save.
            db.Entry(bin).State = EntityState.Detached;
            return WriteError.Invalid("code", DuplicateMessage);
        }
    }
}
