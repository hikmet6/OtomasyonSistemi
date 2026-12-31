using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

internal sealed partial class StockPosting
{
    /// <summary>
    /// The key of a balance: product, bin, batch, storage condition and document. Balances are changed in this order so
    /// two postings never wait for each other in a circle.
    /// </summary>
    private sealed record QuantKey(Guid ProductId, Guid BinId, Guid BatchId, Guid ConditionId, DocumentRef Document) : IComparable<QuantKey>
    {
        public int CompareTo(QuantKey? other)
        {
            if (other is null)
            {
                return 1;
            }

            var result = ProductId.CompareTo(other.ProductId);
            result = result != 0 ? result : BinId.CompareTo(other.BinId);
            result = result != 0 ? result : BatchId.CompareTo(other.BatchId);
            result = result != 0 ? result : ConditionId.CompareTo(other.ConditionId);
            result = result != 0 ? result : Document.Kind.CompareTo(other.Document.Kind);
            return result != 0 ? result : Document.Id.CompareTo(other.Document.Id);
        }
    }

    /// <summary>A batch to find or open for goods that come in.</summary>
    private sealed record NewBatchPlan(
        Guid ProductId, byte[] Fingerprint, DateOnly ReceiptDate, string? LotNo, Guid? SupplierId, DocumentRef Source, KeptPrice? Cost)
    {
        public string Key { get; } = Convert.ToHexString(Fingerprint);
    }

    /// <summary>Where a planned line puts its goods; the batch is the source's, or the new batch's once it is found or opened.</summary>
    private sealed record TargetPlan(Guid BinId, Guid ConditionId, DocumentRef Document);

    /// <summary>
    /// One ledger line to write, with the balance it takes from and the place it puts into. <see cref="SourceNamed"/>: the
    /// line itself named its source bin, so a count lock on it is a refusal; a source the pick chose is picked again.
    /// </summary>
    private sealed record PlannedLine(
        int RequestIndex,
        Guid ProductId,
        decimal Quantity,
        Guid? EnteredUnitId,
        decimal? EnteredQuantity,
        QuantKey? From,
        TargetPlan? To,
        Guid? BatchId,
        NewBatchPlan? NewBatch,
        KeptPrice? Price,
        bool SourceNamed = false);

    /// <summary>A plan, or why there is none. <see cref="Retry"/>: the stock moved meanwhile; read again.</summary>
    private sealed record PlanResult(IReadOnlyList<PlannedLine>? Lines, PostingFailure? Failure, bool Retry = false)
    {
        public static implicit operator PlanResult(PostingFailure failure) => new(null, failure);

        public static implicit operator PlanResult(List<PlannedLine> lines) => new(lines, null);
    }

    /// <summary>
    /// Turns the request into ledger lines: new stock gets its batch and condition; a source is resolved to balances by the
    /// smart pick (a line taking from several balances becomes several lines); a target gets the condition the kind gives it.
    /// </summary>
    private async Task<PlanResult> PlanPostingAsync(PostingRequest request, PostingContext context, CancellationToken cancellationToken)
    {
        var kind = request.Kind;
        var planned = new List<PlannedLine>();
        var used = new Dictionary<Guid, decimal>();
        foreach (var line in context.Lines)
        {
            var source = line.Line.From;
            var target = line.Line.To;
            string Field(string name) => PostingFailure.LineField(line.Index, name);

            if (MovementRules.CreatesStock(kind, line.Line))
            {
                var batch = line.Line.Batch ?? new NewBatch();
                // The batch holds base units, so its cost is per base unit (T2-01, K11); the line keeps the price as entered.
                var cost = MovementRules.PriceIsCost(kind) ? BaseUnitCost(line.Price, line.Factor) : null;
                if (cost is { UnitPrice: > BasePrice.Max })
                {
                    return PostingFailure.Invalid(Field("price"), MovementRules.CostTooLargeMessage, line.Index);
                }

                var date = batch.ReceiptDate ?? Today();
                var lot = BatchFingerprint.NormalizeLot(batch.LotNo);
                var fingerprint = BatchFingerprint.Compute(
                    line.Product.Id, date, lot, batch.SupplierId, batch.SourceDocument, cost?.UnitPrice, cost?.Currency, cost?.Rate);
                planned.Add(new PlannedLine(
                    line.Index, line.Product.Id, line.Quantity, line.Line.UnitId is null ? null : line.Line.UnitId, line.Line.UnitId is null ? null : line.Line.Quantity,
                    null, new TargetPlan(target!.BinId, line.EntryConditionId!.Value, target.Document), null,
                    new NewBatchPlan(line.Product.Id, fingerprint, date, lot, batch.SupplierId, batch.SourceDocument, cost), line.Price));
                continue;
            }

            var binId = source!.BinId ?? (kind == MovementKind.ConditionChange ? target?.BinId : null);
            var filter = new CandidateFilter(
                line.Product.Id,
                [context.BranchId],
                MovementRules.AutoSourceKinds(kind, source.Document),
                source.Document,
                binId,
                source.BatchId,
                source.ConditionId,
                // A release within Hasarlı takes from the receipt's balance of the target bin itself: the document keeps them apart.
                ExcludeBinId: target is not null && kind is not (MovementKind.ConditionChange or MovementKind.ReceiptRelease) ? target.BinId : null,
                SkipCountLocked: binId is null,
                BroughtBy: source.BroughtBy);
            var candidates = (await picker.CandidatesAsync(filter, cancellationToken))
                .Select(c => c with { Quantity = c.Quantity - used.GetValueOrDefault(c.QuantId) })
                .Where(c => c.Quantity > 0)
                .ToList();
            var available = candidates.Sum(c => c.Quantity);
            if (available < line.Quantity)
            {
                var where = !source.BroughtBy.IsNone ? "Kaynak belgenin malından" : binId is { } named && context.Bins.TryGetValue(named, out var bin) ? MovementTexts.At(bin.Code, bin.Kind) : "Bu lokasyonda";
                return new PostingFailure(
                    PostingFailureCode.InsufficientStock, $"{where} {MovementTexts.Number(available)} var, {MovementTexts.Number(line.Quantity)} istendi.", line.Index,
                    Field("quantity"), available);
            }

            foreach (var pick in PickOrder.Allocate(PickOrder.Sort(candidates, context.BranchId), line.Quantity))
            {
                var c = pick.Candidate;
                used[c.QuantId] = used.GetValueOrDefault(c.QuantId) + pick.Take;
                TargetPlan? to = null;
                if (target is not null)
                {
                    var choice = kind switch
                    {
                        MovementKind.ConditionChange => StorageConditionRules.ForChange(line.Product.TracksStorageCondition, c.ConditionId, target.ConditionId, context.Conditions),
                        MovementKind.RestoreFromDamaged or MovementKind.Unreserve => StorageConditionRules.ForRestore(line.Product.TracksStorageCondition, c.ConditionId, target.ConditionId, context.Conditions),
                        _ => StorageConditionRules.ForMove(c.ConditionId, target.ConditionId),
                    };
                    if (choice.Problem is { } problem)
                    {
                        return PostingFailure.Invalid(Field("conditionId"), problem, line.Index);
                    }

                    to = new TargetPlan(target.BinId, choice.Id!.Value, target.Document);
                }

                var entered = line.Line.UnitId is null ? (decimal?)null : pick.Take / line.Factor;
                planned.Add(new PlannedLine(
                    line.Index, line.Product.Id, pick.Take, line.Line.UnitId,
                    entered is { } e && StockQuantityRules.HasAtMostThreeDecimals(e) ? e : null,
                    new QuantKey(c.ProductId, c.BinId, c.BatchId, c.ConditionId, c.Document), to, c.BatchId, null,
                    MovementRules.PriceIsCost(kind) ? null : line.Price, SourceNamed: binId is not null));
            }
        }

        return planned;
    }

    /// <summary>
    /// The cost of one base unit: the price of the entered unit divided by its factor (a box of 12 at 120 is 10 a piece),
    /// with the decimals of <see cref="BasePrice"/>.
    /// </summary>
    private static KeptPrice? BaseUnitCost(KeptPrice? price, decimal factor) =>
        price is null || factor == 1m ? price : price with { UnitPrice = BasePrice.Of(price.UnitPrice, factor) };
}
