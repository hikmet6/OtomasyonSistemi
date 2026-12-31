using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Picking;

internal sealed partial class PickListService
{
    public const string LineNotFoundMessage = "Liste satırı bulunamadı.";

    public const string BinNotFoundMessage = "Raf bulunamadı.";

    public const string OtherLocationMessage = "Raf bu listenin lokasyonunda değil.";

    public const string PlaceMessage = "Mal yalnız bir raftan ya da Gelenler'den toplanır.";

    public const string OverrideMessage = StockPosting.OverrideMessage;

    /// <summary>A line of a picking: where it stood in the form, its list line and its quantity in the base unit.</summary>
    private sealed record Taking(int Index, PickLineRequest Form, PickListLine Line, decimal Quantity);

    /// <summary>
    /// Topla (K5 to K9): one movement from the shelves named into Gidecekler under the source document. The document step
    /// locks the document, then the list's row, and holds the picking against both under those locks: the document takes no more
    /// than it wants, a line no more than it planned. The same key sent again answers from the movement it wrote.
    /// </summary>
    public async Task<PickOutcome<PickResult>> PickAsync(Guid id, PickRequest request, CancellationToken cancellationToken)
    {
        var outcome = await TryPickAsync(id, request, cancellationToken);
        // The same form may have won between this one's look for its key and its refusal, and completed the list with it (E-3):
        // looked up again, it is answered from what was written.
        return outcome.Problem is not null && await operations.FindKeyedAsync(request.IdempotencyKey, cancellationToken) is not null
            ? await TryPickAsync(id, request, cancellationToken)
            : outcome;
    }

    private async Task<PickOutcome<PickResult>> TryPickAsync(Guid id, PickRequest request, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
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

        var (takings, wrong) = await TakingsAsync(id, request.Lines, cancellationToken);
        if (wrong is not null)
        {
            return wrong;
        }

        if (await ReplayAsync(id, takings!, request.IdempotencyKey!, cancellationToken) is { } replayed)
        {
            return replayed;
        }

        var mayOverride = false;
        if (request.OverrideAllocation && !(mayOverride = await operations.MayAsync(InventoryPermissions.AllocationOverride)))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, OverrideMessage);
        }

        // A completed list a reversal reopened must take pickings again: its state is repaired first.
        await RepairListAsync(id, cancellationToken);
        list = await db.PickLists.AsNoTracking().SingleAsync(l => l.Id == id, cancellationToken);
        if (list.ClosedAt is not null)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, PickRules.ClosedMessage, "list");
        }

        if (await CheckBinsAsync(list.BranchId, takings!, cancellationToken) is { } badBin)
        {
            return badBin;
        }

        if (Over(takings!, await PickedAsync(db, [id], cancellationToken)) is { } over)
        {
            return OperationProblem.Invalid($"lines[{over.Index}].quantity", over.Message);
        }

        if (user.UserId is not { } userId)
        {
            return new OperationProblem(StatusCodes.Status401Unauthorized, "Oturum gerekli.");
        }

        var source = new DocumentRef(list.SourceDocumentKind, list.SourceDocumentId);
        var outgoing = await db.Bins.AsNoTracking().Where(b => b.BranchId == list.BranchId && b.Kind == BinKind.Outgoing).Select(b => b.Id).SingleAsync(cancellationToken);
        // In the list's line order, so the parts of a line are read back from the ledger in it (PartsOf).
        var ordered = takings!.OrderBy(t => t.Line.LineNo).ToList();
        var posting = new PostingRequest(
            MovementKind.Pick,
            [.. ordered.Select(t => new PostingLine(
                t.Line.ProductId, t.Form.Quantity, t.Form.UnitId,
                From: new StockSource(BinId: t.Form.FromBinId, BatchId: t.Form.BatchId, ConditionId: t.Form.ConditionId),
                To: new StockTarget(outgoing, Document: source)))],
            request.IdempotencyKey,
            Document: source,
            Fingerprint: StockOperations.Fingerprint(["list:" + id.ToString("N"), .. ordered.Select(t => t.Line.Id.ToString("N"))]),
            NewDocument: PostingDocumentHeader.ForMovement((context, movementId, ct) => HoldToListAsync(context, id, source, ordered, movementId, ct)),
            OverrideAllocation: request.OverrideAllocation);
        var outcome = await stock.PostAsync(posting, new PostingActor(userId, MayOverrideAllocation: mayOverride), cancellationToken);
        if (outcome.Posted is not { } posted)
        {
            // A concurrent send of the same key may have won meanwhile: answer from its movement.
            return await ReplayAsync(id, takings!, request.IdempotencyKey!, cancellationToken) ?? FormProblem(outcome.Failure!, ordered);
        }

        await RepairListAsync(id, cancellationToken);
        return new PickOutcome<PickResult>(new PickResult(await ReadDetailAsync(id, cancellationToken), StockOperations.ToResult(posted)), null);
    }

    /// <summary>The form's lines with their list lines and base quantities; the first that is wrong is named by its field.</summary>
    private async Task<(List<Taking>? Takings, OperationProblem? Problem)> TakingsAsync(
        Guid id, IReadOnlyList<PickLineRequest>? lines, CancellationToken cancellationToken)
    {
        if (lines is not { Count: > 0 } || lines.Any(l => l is null))
        {
            return (null, OperationProblem.Invalid("lines", "En az bir satır girin."));
        }

        if (lines.Count > MovementRules.MaxLines)
        {
            return (null, OperationProblem.Invalid("lines", $"Bir işlemde en çok {MovementRules.MaxLines} satır olur."));
        }

        var known = await db.PickListLines.AsNoTracking().Where(l => l.ListId == id).ToDictionaryAsync(l => l.Id, cancellationToken);
        var productIds = known.Values.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.FindManyAsync(productIds, cancellationToken);
        var factors = lines.Any(l => l.UnitId is not null)
            ? await catalog.GetUnitFactorsAsync(productIds, cancellationToken)
            : new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>();
        var takings = new List<Taking>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var form = lines[i];
            if (!known.TryGetValue(form.LineId, out var line))
            {
                return (null, OperationProblem.Invalid($"lines[{i}].lineId", LineNotFoundMessage));
            }

            var factor = 1m;
            if (form.UnitId is { } unitId && products.GetValueOrDefault(line.ProductId)?.BaseUnitId != unitId
                && factors.GetValueOrDefault(line.ProductId)?.TryGetValue(unitId, out factor) != true)
            {
                return (null, OperationProblem.Invalid($"lines[{i}].unitId", "Birim bu ürünün birimlerinden biri değil."));
            }

            var (quantity, wrong) = StockQuantityRules.ToBase(form.Quantity, factor, products.GetValueOrDefault(line.ProductId)?.BaseUnitAllowsFraction ?? true);
            if ((StockQuantityRules.Check(form.Quantity) ?? wrong) is { } message)
            {
                return (null, OperationProblem.Invalid($"lines[{i}].quantity", message));
            }

            takings.Add(new Taking(i, form, line, quantity));
        }

        return (takings, null);
    }

    /// <summary>Every place named is a shelf or Gelenler of the list's location.</summary>
    private async Task<OperationProblem?> CheckBinsAsync(Guid branchId, IReadOnlyList<Taking> takings, CancellationToken cancellationToken)
    {
        var ids = takings.Select(t => t.Form.FromBinId).Distinct().ToList();
        var bins = await db.Bins.AsNoTracking().Where(b => ids.Contains(b.Id)).Select(b => new { b.Id, b.BranchId, b.Kind }).ToDictionaryAsync(b => b.Id, cancellationToken);
        foreach (var taking in takings)
        {
            var wrong = !bins.TryGetValue(taking.Form.FromBinId, out var bin) ? BinNotFoundMessage
                : bin.BranchId != branchId ? OtherLocationMessage
                : bin.Kind is not (BinKind.Shelf or BinKind.Incoming) ? PlaceMessage
                : null;
            if (wrong is not null)
            {
                return OperationProblem.Invalid($"lines[{taking.Index}].fromBinId", wrong);
            }
        }

        return null;
    }

    /// <summary>The first line of the form that takes its list line past what it planned; null when all fit.</summary>
    private static (int Index, string Message, decimal Left)? Over(IReadOnlyList<Taking> takings, IReadOnlyDictionary<Guid, decimal> picked)
    {
        var asked = new Dictionary<Guid, decimal>();
        foreach (var taking in takings.OrderBy(t => t.Index))
        {
            var before = picked.GetValueOrDefault(taking.Line.Id);
            var sum = asked[taking.Line.Id] = asked.GetValueOrDefault(taking.Line.Id) + taking.Quantity;
            if (PickRules.CheckPick(sum, taking.Line.PlannedQuantity, before) is { } message)
            {
                return (taking.Index, message, Math.Max(0m, taking.Line.PlannedQuantity - before));
            }
        }

        return null;
    }

    /// <summary>
    /// The document step of a picking, in the posting's transaction (K7, K11): the order or transfer is locked and holds the picking
    /// against what it wants; then the list's row is updated while it is open (none updated = closed), what its lines picked is
    /// summed again under that lock and held to the plan, and the picking is written down line by line.
    /// </summary>
    private async Task<PostingFailure?> HoldToListAsync(
        InventoryDbContext context, Guid id, DocumentRef source, IReadOnlyList<Taking> takings, Guid movementId, CancellationToken cancellationToken)
    {
        if (await PickSources.CheckAsync(context, source, [.. takings.Select(t => new OrderTakeLine(t.Line.ProductId, t.Quantity, true))], cancellationToken) is { } refused)
        {
            return refused;
        }

        var now = clock.GetUtcNow();
        var open = await context.PickLists
            .Where(l => l.Id == id && l.ClosedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, user.UserId), cancellationToken);
        if (open == 0)
        {
            return new PostingFailure(PostingFailureCode.Conflict, PickRules.ClosedMessage, Field: "list");
        }

        if (Over(takings, await PickedAsync(context, [id], cancellationToken)) is { } over)
        {
            var index = takings.ToList().FindIndex(t => t.Index == over.Index);
            return new PostingFailure(PostingFailureCode.Conflict, over.Message, index, PostingFailure.LineField(index, "quantity"), over.Left);
        }

        context.PickListPicks.AddRange(takings.GroupBy(t => t.Line.Id).Select(g => new PickListPick
        {
            Id = Guid.CreateVersion7(),
            ListId = id,
            LineId = g.Key,
            MovementId = movementId,
            Quantity = g.Sum(t => t.Quantity),
        }));
        return null;
    }

    /// <summary>What each line of these lists picked; a movement that was reversed counts nothing.</summary>
    private static async Task<Dictionary<Guid, decimal>> PickedAsync(InventoryDbContext context, IReadOnlyCollection<Guid> listIds, CancellationToken cancellationToken) =>
        await context.PickListPicks.AsNoTracking()
            .Where(p => listIds.Contains(p.ListId) && !context.StockMovements.Any(m => m.ReversesMovementId == p.MovementId))
            .GroupBy(p => p.LineId)
            .Select(g => new { g.Key, Quantity = g.Sum(p => p.Quantity) })
            .ToDictionaryAsync(g => g.Key, g => g.Quantity, cancellationToken);

    /// <summary>
    /// The answer to a key already used: its movement when it picked the same quantities for the same lines of this list from
    /// the same places; otherwise 409. Null when the key wrote nothing yet.
    /// </summary>
    private async Task<PickOutcome<PickResult>?> ReplayAsync(Guid id, IReadOnlyList<Taking> takings, string key, CancellationToken cancellationToken)
    {
        if (await operations.FindKeyedAsync(key, cancellationToken) is not { } keyed)
        {
            return null;
        }

        var picks = await db.PickListPicks.AsNoTracking().Where(p => p.MovementId == keyed.Id && p.ListId == id).ToDictionaryAsync(p => p.LineId, p => p.Quantity, cancellationToken);
        var written = await db.StockMovementLines.AsNoTracking().Where(l => l.MovementId == keyed.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        var asked = takings.GroupBy(t => t.Line.Id).ToDictionary(g => g.Key, g => g.Sum(t => t.Quantity));
        var places = takings.GroupBy(t => (t.Line.ProductId, t.Form.FromBinId)).ToDictionary(g => g.Key, g => g.Sum(t => t.Quantity));
        var taken = written.GroupBy(l => (l.ProductId, l.FromBinId ?? Guid.Empty)).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        if (keyed.Kind != MovementKind.Pick || !Same(asked, picks) || !Same(places, taken))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        var result = new StockOperationResult(keyed.Id, true, [.. written.Select(l =>
            new OperationResultLine(l.LineNo, l.ProductId, l.Quantity, l.FromBinId, l.ToBinId, l.BatchId, l.FromConditionId, l.ToConditionId))]);
        return new PickOutcome<PickResult>(new PickResult(await ReadDetailAsync(id, cancellationToken), result), null);

        static bool Same<TKey>(Dictionary<TKey, decimal> first, Dictionary<TKey, decimal> second)
            where TKey : notnull =>
            first.Count == second.Count && first.All(f => second.TryGetValue(f.Key, out var quantity) && quantity == f.Value);
    }

    /// <summary>The engine's refusal in the form's words and order: the posting's lines stand in the list's order, not in the form's.</summary>
    private static OperationProblem FormProblem(PostingFailure failure, IReadOnlyList<Taking> ordered)
    {
        var problem = StockOperations.FromFailure(failure);
        return problem.Field is { } field && LineIndexPattern().Match(field) is { Success: true } match && int.Parse(match.Groups[1].Value, Turkish) is var index && index < ordered.Count
            ? problem with { Field = $"lines[{ordered[index].Index}]{field[match.Length..]}" }
            : problem;
    }

    [GeneratedRegex(@"^lines\[(\d+)\]")]
    private static partial Regex LineIndexPattern();
}
