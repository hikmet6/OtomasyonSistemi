using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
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

    public const string StockedMessage = "Rafta stok var; önce stoğu başka rafa taşıyın.";

    public const string StaleMessage = "Raf siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    /// <summary>What a write answers that lost every attempt to a deadlock.</summary>
    private const string BusyMessage = "Raf şu an değişiyor, tekrar deneyin.";

    public const string ChangedWhileDeletingMessage = "Raf siz silerken başka biri tarafından değiştirildi; listeyi yenileyip yeniden deneyin.";

    public const string HistoryMessage = "Bu rafın stok geçmişi var; silinemez, pasife alınabilir.";

    /// <summary>The location of the count task this request closed with its shelf, once that is committed (T2-05); null when it closed none.</summary>
    public Guid? TaskClosedAt { get; private set; }

    public Task<WriteResult<Bin>> CreateAsync(Guid branchId, CreateBinRequest request, CancellationToken cancellationToken) =>
        Stock.StepRetry.RunAsync(db, () => CreateOnceAsync(branchId, request, cancellationToken), WriteError.Conflict(BusyMessage), cancellationToken);

    /// <summary>One save, so a deadlock leaves no shelf behind: started over, it looks for the code again and builds the shelf again.</summary>
    private async Task<WriteResult<Bin>> CreateOnceAsync(Guid branchId, CreateBinRequest request, CancellationToken cancellationToken)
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

    public Task<WriteResult<Bin>> UpdateAsync(Guid id, UpdateBinRequest request, CancellationToken cancellationToken) =>
        Stock.StepRetry.RunAsync(db, () => UpdateOnceAsync(id, request, cancellationToken), WriteError.Conflict(BusyMessage), cancellationToken);

    private async Task<WriteResult<Bin>> UpdateOnceAsync(Guid id, UpdateBinRequest request, CancellationToken cancellationToken)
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

        if (RowVersions.IsStale(request.RowVersion, bin.RowVersion))
        {
            return WriteError.Conflict(StaleMessage);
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

        var deactivating = bin.IsActive && !request.IsActive;
        if (deactivating && bin.CountLockId is not null)
        {
            return WriteError.Invalid("isActive", Stock.CountLockPolicy.DeactivateMessage);
        }

        if (deactivating && await usage.HasStockAsync(bin.Id, cancellationToken))
        {
            return WriteError.Invalid("isActive", StockedMessage);
        }

        bin.Code = code;
        bin.SortKey = NaturalCode.SortKey(code);
        bin.Note = note;
        bin.IsActive = request.IsActive;
        bin.RowVersion = BinRules.NewRowVersion();
        if (!deactivating)
        {
            return await SaveAsync(bin, cancellationToken);
        }

        // Goods may be coming in meanwhile: the posting holds a shared lock on its target bin until it commits, so the
        // update below waits for it, and the second look inside the transaction sees what it put there.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var saved = await SaveAsync(bin, cancellationToken);
        if (saved.Error is not null)
        {
            return saved;
        }

        if (await usage.HasStockAsync(bin.Id, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.Entry(bin).State = EntityState.Detached;
            return WriteError.Invalid("isActive", StockedMessage);
        }

        // A count may have started meanwhile (issue 12): its lock was set before this update took the row, or it waits
        // for this commit and then finds the shelf passive.
        if (await db.Bins.AsNoTracking().AnyAsync(b => b.Id == bin.Id && b.CountLockId != null, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.Entry(bin).State = EntityState.Detached;
            return WriteError.Invalid("isActive", Stock.CountLockPolicy.DeactivateMessage);
        }

        // An inactive shelf cannot be counted: its count task would wait for ever (T2-05, K6). The update above holds the row.
        var tasks = await CountTaskStore.CloseAsync(
            db, bin.Id, CountTaskCloseKind.BinClosed, null, bin.UpdatedBy, bin.UpdatedAt ?? bin.CreatedAt, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        TaskClosedAt = tasks > 0 ? bin.BranchId : null;
        return saved;
    }

    /// <summary>
    /// Opens many shelf bins at a location from pasted lines (issue 09; the Excel import of 13 and the opening-stock
    /// import of 14 go through here too). Every code is reported: new, already there (skipped, not an error) or
    /// invalid with the reason. Nothing is written on a dry run or when a single code is invalid; otherwise every new
    /// bin is written in one save, so the list goes in whole or not at all.
    /// </summary>
    public Task<WriteResult<BinBatchResult>> CreateManyAsync(
        Guid branchId, IReadOnlyList<string?>? lines, string? note, bool dryRun, CancellationToken cancellationToken,
        IReadOnlyList<string?>? lineNotes = null) =>
        Stock.StepRetry.RunAsync(
            db, () => CreateManyOnceAsync(branchId, lines, note, dryRun, lineNotes, cancellationToken), WriteError.Conflict(BusyMessage), cancellationToken);

    private async Task<WriteResult<BinBatchResult>> CreateManyOnceAsync(
        Guid branchId, IReadOnlyList<string?>? lines, string? note, bool dryRun, IReadOnlyList<string?>? lineNotes, CancellationToken cancellationToken)
    {
        if (!await branches.ExistsAsync(branchId, cancellationToken))
        {
            return WriteError.NotFound;
        }

        if (!BinRules.TryNote(note, out var cleanNote))
        {
            return WriteError.Invalid("note", BinRules.NoteMessage);
        }

        // Issue 13: the Excel shelf template carries a note per row; a blank one falls back to the shared note.
        bool NoteOf(int line, out string? clean)
        {
            var own = lineNotes is not null && line - 1 < lineNotes.Count ? lineNotes[line - 1] : null;
            if (string.IsNullOrWhiteSpace(own))
            {
                clean = cleanNote;
                return true;
            }

            return BinRules.TryNote(own, out clean);
        }

        var paste = BinPasteParser.Parse(lines ?? []);
        if (paste.Count == 0)
        {
            return WriteError.Invalid("codes", "Eklenecek raf kodu yok; her satıra bir kod yazın.");
        }

        if (paste.Count > BinPasteParser.MaxCodes)
        {
            return WriteError.Invalid("codes", $"Bir seferde en fazla {BinPasteParser.MaxCodes} raf kodu eklenebilir; listeyi bölün.");
        }

        var normalized = paste.Entries
            .Select(entry => (Entry: entry, Valid: BinCodeRules.TryNormalize(entry.Text, out var code, out var message), Code: code, Message: message))
            .ToList();
        var candidates = normalized.Where(n => n.Valid).Select(n => n.Code).ToList();
        var existing = (await db.Bins.AsNoTracking()
                .Where(b => b.BranchId == branchId && candidates.Contains(b.Code))
                .Select(b => b.Code)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        var items = normalized.Select(n =>
        {
            var repeated = n.Entry.Occurrences > 1 ? $"Listede {n.Entry.Occurrences} kez geçiyor; bir kez sayıldı." : null;
            if (!n.Valid)
            {
                return new BinBatchItem(n.Entry.Line, n.Entry.Text, BinBatchOutcome.Invalid, n.Message);
            }

            if (!NoteOf(n.Entry.Line, out _))
            {
                return new BinBatchItem(n.Entry.Line, n.Code, BinBatchOutcome.Invalid, BinRules.NoteMessage);
            }

            return existing.Contains(n.Code)
                ? new BinBatchItem(n.Entry.Line, n.Code, BinBatchOutcome.Exists, repeated ?? "Bu lokasyonda zaten var; atlandı.")
                : new BinBatchItem(n.Entry.Line, n.Code, BinBatchOutcome.Create, repeated);
        }).ToList();

        if (dryRun || items.Any(i => i.Outcome == BinBatchOutcome.Invalid))
        {
            return new BinBatchResult(items, 0, Applied: false);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var created = items.Where(i => i.Outcome == BinBatchOutcome.Create).Select(i => new Bin
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            BranchId = branchId,
            Kind = BinKind.Shelf,
            Code = i.Code,
            SortKey = NaturalCode.SortKey(i.Code),
            Note = NoteOf(i.Line, out var lineNote) ? lineNote : cleanNote,
            IsActive = true,
        }).ToList();
        db.Bins.AddRange(created);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.BranchCodeIndex))
        {
            // Someone opened one of the codes after the check; the save was one transaction, so nothing went in.
            foreach (var bin in created)
            {
                db.Entry(bin).State = EntityState.Detached;
            }

            return WriteError.Invalid("codes", "Liste kontrol edildikten sonra bu kodlardan biri açıldı; hiçbir raf eklenmedi. Yeniden kontrol edin.");
        }

        return new BinBatchResult(items, created.Count, Applied: true);
    }

    /// <summary>Deletes an empty shelf bin that never held stock; null when it is gone.</summary>
    public Task<WriteError?> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        byte[]? seen = null;
        return Stock.StepRetry.RunAsync<WriteError?>(db, DeleteOnceAsync, WriteError.Conflict(BusyMessage), cancellationToken);

        async Task<WriteError?> DeleteOnceAsync()
        {
            var bin = await db.Bins.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
            if (bin is null)
            {
                // Deleted by someone else while this one started over: gone, as below.
                return seen is null ? WriteError.NotFound : null;
            }

            // The request carries no version, so the shelf meant is the one the first attempt read: an edit since then is answered
            // as one that comes between the read and the delete of a single attempt.
            if (seen is not null && !seen.AsSpan().SequenceEqual(bin.RowVersion))
            {
                return WriteError.Conflict(ChangedWhileDeletingMessage);
            }

            seen = bin.RowVersion;
            return await DeleteAsync(bin, cancellationToken);
        }
    }

    private async Task<WriteError?> DeleteAsync(Bin bin, CancellationToken cancellationToken)
    {
        if (BinAreas.IsArea(bin.Kind))
        {
            return WriteError.Invalid("bin", AreaMessage);
        }

        if (bin.CountLockId is not null)
        {
            return WriteError.Invalid("bin", Stock.CountLockPolicy.DeleteMessage);
        }

        if (await usage.HasStockAsync(bin.Id, cancellationToken) || await usage.HasMovementsAsync(bin.Id, cancellationToken))
        {
            return WriteError.Invalid("bin", HistoryMessage);
        }

        db.Bins.Remove(bin);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone else deleted it meanwhile: it is gone, which is what was asked. An edit that came first is not that.
            db.Entry(bin).State = EntityState.Detached;
            if (await db.Bins.AnyAsync(b => b.Id == bin.Id, cancellationToken))
            {
                return WriteError.Conflict(ChangedWhileDeletingMessage);
            }
        }
        catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
        {
            // Goods came in or went out meanwhile: the ledger and the balances keep the bin.
            db.Entry(bin).State = EntityState.Detached;
            return WriteError.Invalid("bin", HistoryMessage);
        }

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
        catch (DbUpdateConcurrencyException)
        {
            // Someone else changed or deleted the bin between reading and saving it.
            db.Entry(bin).State = EntityState.Detached;
            return await db.Bins.AnyAsync(b => b.Id == bin.Id, cancellationToken) ? WriteError.Conflict(StaleMessage) : WriteError.NotFound;
        }
    }
}
