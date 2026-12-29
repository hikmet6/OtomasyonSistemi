using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Putaway;

internal sealed partial class PutawayService
{
    public const string LineNotFoundMessage = "Liste satırı bulunamadı.";

    public const string BinNotFoundMessage = "Raf bulunamadı.";

    public const string ShelfOnlyMessage = "Raflama yalnız bir rafa yapılır.";

    public const string OtherLocationMessage = "Raf bu listenin lokasyonunda değil.";

    /// <summary>
    /// Rafla (K5): a Move of one line's goods from Gelenler to an active shelf of the list's location, under the list. A list
    /// for no source takes the goods by the smart pick; a list for a source splits that source's Gelenler batches by
    /// receipt date. The document step locks the list's row (shelvings of one list queue up), refuses a closed list, sums
    /// what the ledger shelved and holds it to the plan, and refuses a counted shelf whatever the count-lock setting says.
    /// The same key sent again answers from the movement it wrote (the split depends on the stock, so the service compares
    /// the list, product, shelf and total itself).
    /// </summary>
    public async Task<PutawayOutcome<ShelveResult>> ShelveAsync(Guid id, Guid lineId, ShelveRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return OperationProblem.Invalid("idempotencyKey", PutawayRules.KeyRequiredMessage);
        }

        if (request.IdempotencyKey.Length > MovementRules.KeyLength)
        {
            return OperationProblem.Invalid("idempotencyKey", $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir.");
        }

        var (list, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await access.CanOperateAsync(list!.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        var line = await db.PutawayListLines.AsNoTracking().SingleOrDefaultAsync(l => l.Id == lineId && l.ListId == id, cancellationToken);
        if (line is null)
        {
            return new OperationProblem(StatusCodes.Status404NotFound, LineNotFoundMessage);
        }

        // The quantity in the base unit: the plan and the ledger count in it.
        var quantity = request.Quantity;
        if (request.UnitId is { } unitId)
        {
            if (await catalog.GetUnitFactorAsync(line.ProductId, unitId, cancellationToken) is not { } factor)
            {
                return OperationProblem.Invalid("unitId", "Birim bu ürünün birimlerinden biri değil.");
            }

            quantity = request.Quantity * factor;
            if (decimal.Round(quantity, 3) != quantity)
            {
                return OperationProblem.Invalid("quantity", StockQuantityRules.ConversionMessage);
            }
        }

        if (await ReplayAsync(id, line, request, quantity, cancellationToken) is { } replayed)
        {
            return replayed;
        }

        if (StockQuantityRules.Check(quantity) is { } quantityProblem)
        {
            return OperationProblem.Invalid("quantity", quantityProblem);
        }

        // A completed list a reversal reopened must take shelvings again: its state is repaired first.
        await RepairListAsync(id, cancellationToken);
        list = await db.PutawayLists.AsNoTracking().SingleAsync(l => l.Id == id, cancellationToken);
        if (list.ClosedAt is not null)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, PutawayRules.ClosedMessage, "list");
        }

        var bin = await db.Bins.AsNoTracking().Where(b => b.Id == request.ToBinId)
            .Select(b => new { b.Id, b.BranchId, b.Kind })
            .SingleOrDefaultAsync(cancellationToken);
        if (bin is null)
        {
            return OperationProblem.Invalid("toBinId", BinNotFoundMessage);
        }

        if (bin.BranchId != list.BranchId)
        {
            return OperationProblem.Invalid("toBinId", OtherLocationMessage);
        }

        if (bin.Kind != BinKind.Shelf)
        {
            return OperationProblem.Invalid("toBinId", ShelfOnlyMessage);
        }

        var key = new ProductCondition(line.ProductId, line.ConditionId);
        var shelved = (await queries.ShelvedAsync([id], cancellationToken)).GetValueOrDefault((id, key));
        if (PutawayRules.CheckShelve(quantity, line.PlannedQuantity, shelved) is { } over)
        {
            return OperationProblem.Invalid("quantity", over);
        }

        var source = new DocumentRef(list.SourceDocumentKind, list.SourceDocumentId);
        var incoming = await db.Bins.AsNoTracking()
            .Where(b => b.BranchId == list.BranchId && b.Kind == BinKind.Incoming)
            .Select(b => b.Id)
            .SingleAsync(cancellationToken);
        var (lines, shortage) = await LinesAsync(line, source, incoming, request.ToBinId, quantity, cancellationToken);
        if (shortage is not null)
        {
            return shortage;
        }

        if (user.UserId is not { } userId)
        {
            return new OperationProblem(StatusCodes.Status401Unauthorized, "Oturum gerekli.");
        }

        var posting = new PostingRequest(
            MovementKind.Move,
            lines,
            request.IdempotencyKey,
            Document: new DocumentRef(DocumentKind.PutawayList, id),
            NewDocument: new PostingDocumentHeader((context, ct) => HoldToPlanAsync(context, id, line, request.ToBinId, quantity, ct)));
        var outcome = await stock.PostAsync(posting, new PostingActor(userId), cancellationToken);
        if (outcome.Posted is not { } posted)
        {
            // A concurrent send of the same key may have won meanwhile: answer from its movement.
            return await ReplayAsync(id, line, request, quantity, cancellationToken) ?? FormProblem(outcome.Failure!);
        }

        await RepairListAsync(id, cancellationToken);
        return new PutawayOutcome<ShelveResult>(new ShelveResult(await ReadDetailAsync(id, cancellationToken), ToResult(posted)), null);
    }

    /// <summary>
    /// The posting lines of a shelving: for a list of no source, one line from Gelenler in the line's condition (the smart
    /// pick finds the batch); for a list of a source, that source's Gelenler batches by receipt date, short of which the
    /// shelving is refused with what there is.
    /// </summary>
    private async Task<(IReadOnlyList<PostingLine> Lines, OperationProblem? Problem)> LinesAsync(
        PutawayListLine line, DocumentRef source, Guid incoming, Guid toBinId, decimal quantity, CancellationToken cancellationToken)
    {
        var target = new StockTarget(toBinId);
        if (source.IsNone)
        {
            return ([new PostingLine(line.ProductId, quantity, From: new StockSource(BinId: incoming, ConditionId: line.ConditionId), To: target)], null);
        }

        var balances = await (
            from q in db.StockQuants.AsNoTracking()
            join b in db.Batches on q.BatchId equals b.Id
            where q.ProductId == line.ProductId && q.BinId == incoming && q.ConditionId == line.ConditionId && q.Quantity > 0
                && q.DocumentKind == DocumentKind.None && b.SourceDocumentKind == source.Kind && b.SourceDocumentId == source.Id
            select new BatchBalance(q.BatchId, b.ReceiptDate, q.Quantity))
            .ToListAsync(cancellationToken);
        var split = PutawayRules.Split(balances, quantity);
        var covered = split.Sum(s => s.Quantity);
        if (covered < quantity)
        {
            return ([], new OperationProblem(
                StatusCodes.Status409Conflict,
                $"Gelenler'de bu belgenin malından {Amount(covered)} var, {Amount(quantity)} istendi.",
                "quantity",
                covered));
        }

        return ([.. split.Select(s => new PostingLine(
            line.ProductId, s.Quantity, From: new StockSource(BinId: incoming, BatchId: s.BatchId, ConditionId: line.ConditionId), To: target))], null);
    }

    /// <summary>
    /// The document step of a shelving, in the posting's transaction: the list's row is updated while it is open (its lock
    /// queues the shelvings of one list; none updated = closed), the ledger's shelved quantity is summed again under that
    /// lock and held to the plan, and a counted shelf is refused whatever the count-lock setting says (issue 02).
    /// </summary>
    private async Task<PostingFailure?> HoldToPlanAsync(
        InventoryDbContext context, Guid id, PutawayListLine line, Guid toBinId, decimal quantity, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var open = await context.PutawayLists
            .Where(l => l.Id == id && l.ClosedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, user.UserId), cancellationToken);
        if (open == 0)
        {
            return new PostingFailure(PostingFailureCode.Conflict, PutawayRules.ClosedMessage, Field: "list");
        }

        var shelved = (await new PutawayQueries(context).ShelvedAsync([id], cancellationToken))
            .GetValueOrDefault((id, new ProductCondition(line.ProductId, line.ConditionId)));
        if (PutawayRules.CheckShelve(quantity, line.PlannedQuantity, shelved) is { } over)
        {
            return PostingFailure.Invalid("quantity", over);
        }

        var target = await context.Bins.AsNoTracking().Where(b => b.Id == toBinId).Select(b => new { b.Kind, b.CountLockId }).SingleAsync(cancellationToken);
        return CountLockPolicy.Check(LockDirection.Entry, target.CountLockId, ownCount: null, blocksEntry: true, target.Kind) is { } counted
            ? PostingFailure.Invalid(PostingFailure.LineField(0, "to"), counted, 0)
            : null;
    }

    /// <summary>
    /// The answer to a key already used: its movement when it shelved this line of this list to the same shelf, the same
    /// total; otherwise 409. Null when the key wrote nothing yet.
    /// </summary>
    private async Task<PutawayOutcome<ShelveResult>?> ReplayAsync(
        Guid id, PutawayListLine line, ShelveRequest request, decimal quantity, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var keyed = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.IdempotencyKey == request.IdempotencyKey)
            .Select(m => new { m.Id, m.Kind, m.DocumentKind, m.DocumentId })
            .SingleOrDefaultAsync(cancellationToken);
        if (keyed is null)
        {
            return null;
        }

        var written = await db.StockMovementLines.AsNoTracking().Where(l => l.MovementId == keyed.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        var same = keyed.Kind == MovementKind.Move && keyed.DocumentKind == DocumentKind.PutawayList && keyed.DocumentId == id
            && written.All(l => l.ProductId == line.ProductId && l.ToBinId == request.ToBinId && l.FromConditionId == line.ConditionId)
            && written.Sum(l => l.Quantity) == quantity;
        if (!same)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        var result = new StockOperationResult(keyed.Id, true, [.. written.Select(l =>
            new OperationResultLine(l.LineNo, l.ProductId, l.Quantity, l.FromBinId, l.ToBinId, l.BatchId, l.FromConditionId, l.ToConditionId))]);
        return new PutawayOutcome<ShelveResult>(new ShelveResult(await ReadDetailAsync(id, cancellationToken), result), null);
    }

    private static StockOperationResult ToResult(PostedMovement posted) =>
        new(posted.MovementId, posted.AlreadyPosted, [.. posted.Lines.Select(l =>
            new OperationResultLine(l.LineNo, l.ProductId, l.Quantity, l.FromBinId, l.ToBinId, l.BatchId, l.FromConditionId, l.ToConditionId))]);

    /// <summary>
    /// The engine's refusal in the shelving form's words: the form has no lines (a source list's batches become several),
    /// so <c>lines[1].toBinId</c> is <c>toBinId</c>.
    /// </summary>
    private static OperationProblem FormProblem(PostingFailure failure)
    {
        var problem = StockOperations.FromFailure(failure);
        return problem.Field is { } field && field.StartsWith("lines[", StringComparison.Ordinal) && field.IndexOf("].", StringComparison.Ordinal) is var end and > 0
            ? problem with { Field = field[(end + 2)..] }
            : problem;
    }
}
