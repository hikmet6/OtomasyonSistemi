using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

internal sealed partial class StockPosting
{
    public const string AlreadyReversedMessage = "Bu hareket zaten geri alındı.";

    public const string ReversalOfReversalMessage = "Ters hareketin tersi alınamaz; gerekiyorsa yeni bir işlem yapın.";

    public const string TransferReversalMessage = "Transfer hareketi transfer ekranından düzeltilir.";

    /// <summary>
    /// Posts the reverse of a movement: every line with its source and target swapped, the same batch, condition and
    /// document, so the balances return to where they were. The same rules hold (no balance below zero, no goods into an
    /// inactive bin, none out of a counted one); when the goods have moved on since, nothing is written and the worker
    /// corrects that first. The original lines stay as they are. A document step runs in the same transaction. A transfer's
    /// own steps are put right by its next steps, never by a reversal (T2-06, K3), so a reversal is always at one location.
    /// </summary>
    public async Task<PostingOutcome> ReverseAsync(
        Guid movementId, string? reason, PostingActor actor, CancellationToken cancellationToken = default, PostingDocumentHeader? document = null)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return PostingFailure.Invalid("reason", "Ters hareket için gerekçe yazın.");
        }

        if (reason.Trim().Length > MovementRules.ReasonLength)
        {
            return PostingFailure.Invalid("reason", $"Gerekçe en çok {MovementRules.ReasonLength} karakter olabilir.");
        }

        var original = await db.StockMovements.AsNoTracking().Include(m => m.Lines).SingleOrDefaultAsync(m => m.Id == movementId, cancellationToken);
        if (original is null)
        {
            return PostingFailure.NotFound("movementId", "Hareket bulunamadı.");
        }

        if (original.Kind == MovementKind.Reversal)
        {
            return PostingFailure.Invalid("movementId", ReversalOfReversalMessage);
        }

        if (MovementTexts.IsCorrectedByTransfer(original.Kind, original.DocumentKind))
        {
            return PostingFailure.Invalid("movementId", TransferReversalMessage);
        }

        if (await db.StockMovements.AnyAsync(m => m.ReversesMovementId == movementId, cancellationToken))
        {
            return PostingFailure.Invalid("movementId", AlreadyReversedMessage);
        }

        var binIds = original.Lines.SelectMany(l => new[] { l.FromBinId, l.ToBinId }).OfType<Guid>().Distinct().ToList();
        var bins = await db.Bins.AsNoTracking().Where(b => binIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken);
        var branchId = bins.Values.Select(b => b.BranchId).First();
        var level = (await access.ListAsync(actor.UserId, cancellationToken)).FirstOrDefault(e => e.BranchId == branchId)?.Level;
        if (level != BranchAccessLevel.Operate)
        {
            return new PostingFailure(PostingFailureCode.Forbidden, NoAccessMessage);
        }

        var lines = original.Lines.OrderBy(l => l.LineNo).Select(l => new PlannedLine(
            l.LineNo - 1,
            l.ProductId,
            l.Quantity,
            l.EnteredUnitId,
            l.EnteredQuantity,
            l.ToBinId is { } to ? new QuantKey(l.ProductId, to, l.BatchId, l.ToConditionId!.Value, new DocumentRef(l.ToDocumentKind, l.ToDocumentId)) : null,
            l.FromBinId is { } from ? new TargetPlan(from, l.FromConditionId!.Value, new DocumentRef(l.FromDocumentKind, l.FromDocumentId)) : null,
            l.BatchId,
            null,
            null,
            // The reversal's sources are fixed, never picked: a locked one is refused at once (review 12, I-1).
            SourceNamed: true)).ToList();
        var context = new PostingContext
        {
            BranchId = branchId, Bins = bins, Conditions = [], Lines = [], Kind = MovementKind.Reversal,
        };
        var header = new MovementHeader(
            MovementKind.Reversal, reason.Trim(), null, original.PartyId, new DocumentRef(original.DocumentKind, original.DocumentId), null, null, movementId, document);
        var companyId = await company.GetCompanyIdAsync(cancellationToken);

        var outcome = await WriteAsync(
            companyId, actor, header, context, _ => Task.FromResult<PlanResult>(lines), (Lowered(lines, bins), [.. lines.Select(l => l.ProductId).Distinct()]), cancellationToken,
            (line, available) => new PostingFailure(
                PostingFailureCode.InsufficientStock,
                $"Geri alınamıyor: {bins[line.From!.BinId].Code} rafında yeterli mal yok ({MovementTexts.Number(available)} var, {MovementTexts.Number(line.Quantity)} gerekiyor).",
                line.RequestIndex,
                PostingFailure.LineField(line.RequestIndex, "quantity"),
                available));

        // A concurrent reversal of the same movement took the goods first and committed: say that, not the shortfall.
        if (outcome.Failure is { Code: PostingFailureCode.InsufficientStock }
            && await db.StockMovements.AnyAsync(m => m.ReversesMovementId == movementId, cancellationToken))
        {
            return PostingFailure.Invalid("movementId", AlreadyReversedMessage);
        }

        return outcome;
    }

    /// <summary>The products a fixed plan takes out of shelves and Gelenler together: undoing an entry does, undoing a sale does not.</summary>
    private static List<Guid> Lowered(IReadOnlyList<PlannedLine> lines, Dictionary<Guid, Bin> bins)
    {
        decimal Side(Guid? binId, decimal quantity) => binId is { } id && bins[id].Kind is BinKind.Shelf or BinKind.Incoming ? quantity : 0m;
        return [.. lines.GroupBy(l => l.ProductId).Where(g => g.Sum(l => Side(l.From?.BinId, l.Quantity) - Side(l.To?.BinId, l.Quantity)) > 0).Select(g => g.Key)];
    }
}
