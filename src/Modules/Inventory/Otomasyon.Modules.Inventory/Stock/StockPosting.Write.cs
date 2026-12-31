using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Notifications;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Stock;

internal sealed partial class StockPosting
{
    /// <summary>The stock moved between reading and writing; the attempt starts over.</summary>
    private sealed class RetryAttempt : Exception;

    /// <summary>A bin row as read under the posting's shared lock.</summary>
    private sealed class BinLockRow
    {
        public Guid Id { get; set; }

        public bool IsActive { get; set; }

        public Guid? CountLockId { get; set; }

        public BinKind Kind { get; set; }
    }

    /// <summary>
    /// Writes a movement in one transaction, attempt by attempt: lock the allocation rows of the products it may
    /// lower (<paramref name="products"/>), plan (resolve sources), share-lock the bins and re-check them, find or open
    /// batches, change the balances in key order, add the movement and its lines, hold them against what is allocated to
    /// orders (T2-03), add the document that takes a number (T2-04) and the notifications (T2-13; the orders that wait are looked at
    /// right after the plan), commit, then run the hooks. When an exit finds less than planned, <paramref name="shortfall"/> says what to answer; when it gives null,
    /// the attempt starts over. A deadlock is retried at most <see cref="MaxAttempts"/> times in all; stock that moved
    /// meanwhile is retried up to <see cref="MaxMovedAttempts"/> times, since each such retry means another posting
    /// committed (racers aiming at the same first balance pick again while stock is left instead of answering "busy").
    /// </summary>
    private async Task<PostingOutcome> WriteAsync(
        Guid companyId,
        PostingActor actor,
        MovementHeader header,
        PostingContext context,
        Func<CancellationToken, Task<PlanResult>> plan,
        (IReadOnlyCollection<Guid> Takes, IReadOnlyCollection<Guid> Moves) products,
        CancellationToken cancellationToken,
        Func<PlannedLine, decimal, PostingFailure?>? shortfall = null)
    {
        var deadlocks = 0;
        var moved = 0;
        while (deadlocks < MaxAttempts && moved < MaxMovedAttempts)
        {
            db.ChangeTracker.Clear();
            notifications.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            try
            {
                // The allocation rows come first in the one lock order (T2-03, K9), before the plan reads the stock.
                var held = await LockAllocationsAsync(header, context, products.Takes, products.Moves, cancellationToken);
                var planned = await plan(cancellationToken);
                if (planned.Failure is { } planFailure)
                {
                    return planFailure;
                }

                var lines = planned.Lines!;
                await MeasureAsync(held, context, lines, cancellationToken);
                await WatchArrivalsAsync(held, header, context, lines, cancellationToken);
                foreach (var probe in probes)
                {
                    await probe.AfterPlanAsync(cancellationToken);
                }

                if (await CheckLockedBinsAsync(context, lines, cancellationToken) is { } binFailure)
                {
                    return binFailure;
                }

                var batches = await EnsureBatchesAsync(companyId, actor, lines, cancellationToken);
                if (await ApplyBalancesAsync(context, lines, batches, shortfall, cancellationToken) is { } shortage)
                {
                    return shortage;
                }

                await LockHeadersAsync(held, header, cancellationToken);

                // The document step is written first, in this transaction: it stands only with its movement, and a refusal
                // of its own ends the posting (the transaction is rolled back when it is disposed).
                var movementId = Guid.CreateVersion7();
                if (header.NewDocument is { } document)
                {
                    if (await document.RunAsync(db, movementId, cancellationToken) is { } refused)
                    {
                        db.ChangeTracker.Clear();
                        return refused;
                    }

                    await db.SaveChangesAsync(cancellationToken);
                    await RefreshAsync(held, header, cancellationToken);
                }

                var movement = NewMovement(movementId, companyId, context, actor, header, lines, batches);
                db.StockMovements.Add(movement);
                await db.SaveChangesAsync(cancellationToken);
                if (await AllocateAsync(held, movement, header, actor, lines, cancellationToken) is { } allocated)
                {
                    db.ChangeTracker.Clear();
                    return allocated;
                }

                if (header.NewDocument?.FinishAsync is { } finish)
                {
                    await finish(db, movement.Id, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                }

                await arrivals.AfterAsync(cancellationToken, fetched: Fetched(held, movement));
                await notifications.SaveAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                await NotifyAsync(movement, context, held, cancellationToken);
                return new PostedMovement(
                    movement.Id, AlreadyPosted: false, [.. movement.Lines.Select((l, i) => ToPosted(l, lines[i].RequestIndex))]);
            }
            catch (Exception exception) when (exception is RetryAttempt || ArrivalNotifications.StartsOver(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                moved++;
            }
            catch (Exception exception) when (IsDeadlock(exception))
            {
                // SQL Server already rolled the transaction back.
                deadlocks++;
                logger.LogInformation("Stock posting lost deadlock {Deadlock}; retrying.", deadlocks);
            }
            catch (DbUpdateException exception) when (header.IdempotencyKey is not null
                && (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.IdempotencyIndex)
                    || (header.NewDocument is { UniqueIndex: { } opened } && ApiProblems.IsUniqueViolation(exception, opened))))
            {
                // A concurrent send of the same key won and committed (its movement, or the document it opens); PostAsync
                // answers with its result.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return new PostingFailure(PostingFailureCode.Conflict, BusyMessage);
            }
            catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.ReversalIndex))
            {
                await transaction.RollbackAsync(cancellationToken);
                return PostingFailure.Invalid("movementId", AlreadyReversedMessage);
            }

            db.ChangeTracker.Clear();
            if (deadlocks < MaxAttempts && moved < MaxMovedAttempts)
            {
                var tries = deadlocks + moved;
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * (1 << Math.Min(tries - 1, 3))), cancellationToken);
            }
        }

        return new PostingFailure(PostingFailureCode.Conflict, BusyMessage);
    }

    /// <summary>
    /// Share-locks every bin the plan touches until commit (in id order) and re-reads it: no goods into an inactive bin, no
    /// goods out of a count-locked one and, while the setting says so, none into it (<see cref="CountLockPolicy"/>; the
    /// count's own difference passes its lock). Deactivating a bin, starting or ending a count take an exclusive lock
    /// first, so they wait for this posting, or this posting waits for them and sees the bin as they left it.
    /// </summary>
    private async Task<PostingFailure?> CheckLockedBinsAsync(PostingContext context, IReadOnlyList<PlannedLine> lines, CancellationToken cancellationToken)
    {
        var blocksEntry = countLock.CurrentValue.BlocksEntry;
        // A count's own difference holds its bin alone from here on: its step looks at what else passed the bin and closes the
        // bin's task (T2-10, K2), and taking the exclusive lock only then would deadlock with a posting that waits here.
        var hint = context.OwnCount is null ? "REPEATABLEREAD" : "XLOCK, HOLDLOCK";
        var ids = lines.SelectMany(l => new[] { l.From?.BinId, l.To?.BinId }).OfType<Guid>().Distinct().Order().ToList();
        var locked = new Dictionary<Guid, BinLockRow>(ids.Count);
        foreach (var chunk in ids.Chunk(1000))
        {
            var parameters = chunk.Select((id, i) => new SqlParameter($"@b{i}", SqlDbType.UniqueIdentifier) { Value = id }).ToArray();
            var sql = $"SELECT Id, IsActive, CountLockId, CAST(Kind AS int) AS Kind FROM inventory.Bins WITH ({hint}, ROWLOCK) WHERE Id IN ({string.Join(", ", parameters.Select(p => p.ParameterName))})";
            foreach (var row in await db.Database.SqlQueryRaw<BinLockRow>(sql, parameters).ToListAsync(cancellationToken))
            {
                locked[row.Id] = row;
            }
        }

        foreach (var line in lines)
        {
            string Field(string name) => PostingFailure.LineField(line.RequestIndex, name);
            if (line.To is { } to && locked.TryGetValue(to.BinId, out var target))
            {
                if (!target.IsActive)
                {
                    return PostingFailure.Invalid(Field("to"), InactiveTargetMessage, line.RequestIndex);
                }

                if (CountLockPolicy.Check(LockDirection.Entry, target.CountLockId, context.OwnCount, blocksEntry, target.Kind) is { } entryLock)
                {
                    return PostingFailure.Invalid(Field("to"), entryLock, line.RequestIndex);
                }
            }

            if (line.From is { } from && locked.TryGetValue(from.BinId, out var source)
                && CountLockPolicy.Check(LockDirection.Exit, source.CountLockId, context.OwnCount, blocksEntry, source.Kind) is { } exitLock)
            {
                // A bin the line named is refused; a bin the pick chose got locked meanwhile, so pick again, even when another
                // line of the posting names that bin (review 10, M-5).
                if (line.SourceNamed)
                {
                    return PostingFailure.Invalid(Field("from"), exitLock, line.RequestIndex);
                }

                throw new RetryAttempt();
            }

            if (line.From is { } gone && !locked.ContainsKey(gone.BinId) || line.To is { } missing && !locked.ContainsKey(missing.BinId))
            {
                return PostingFailure.NotFound(Field("from"), "Raf bulunamadı.", line.RequestIndex);
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the batch of every new-stock line by its fingerprint, opening the missing ones (in fingerprint order). A batch
    /// opened by a concurrent posting meanwhile is read back instead. A batch whose price was corrected takes no more goods
    /// (T2-01, K11): the line goes to the next generation of the fingerprint, found or opened the same way. The answer maps
    /// each plan's own key to its batch.
    /// </summary>
    private async Task<Dictionary<string, Guid>> EnsureBatchesAsync(
        Guid companyId, PostingActor actor, IReadOnlyList<PlannedLine> lines, CancellationToken cancellationToken)
    {
        var plans = lines.Select(l => l.NewBatch).OfType<NewBatchPlan>().GroupBy(p => p.Key).Select(g => g.First()).OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
        var found = new Dictionary<string, Guid>(StringComparer.Ordinal);
        if (plans.Count == 0)
        {
            return found;
        }

        var productIds = plans.Select(p => p.ProductId).Distinct().ToList();
        for (var round = 0; ; round++)
        {
            var existing = new Dictionary<string, (Guid Id, bool Corrected)>(StringComparer.Ordinal);
            foreach (var chunk in productIds.Chunk(1000))
            {
                var batches = await db.Batches.AsNoTracking()
                    .Where(b => chunk.Contains(b.ProductId))
                    .Select(b => new { b.Id, b.Fingerprint, Corrected = db.BatchCostCorrections.Any(c => c.BatchId == b.Id) })
                    .ToListAsync(cancellationToken);
                foreach (var batch in batches)
                {
                    existing[Convert.ToHexString(batch.Fingerprint)] = (batch.Id, batch.Corrected);
                }
            }

            var missing = new List<(NewBatchPlan Plan, byte[] Fingerprint)>();
            foreach (var plan in plans)
            {
                var fingerprint = plan.Fingerprint;
                for (var generation = 2; existing.TryGetValue(Convert.ToHexString(fingerprint), out var corrected) && corrected.Corrected; generation++)
                {
                    fingerprint = BatchFingerprint.Generation(plan.Fingerprint, generation);
                }

                if (existing.TryGetValue(Convert.ToHexString(fingerprint), out var match))
                {
                    found[plan.Key] = match.Id;
                }
                else
                {
                    missing.Add((plan, fingerprint));
                }
            }

            if (missing.Count == 0)
            {
                return found;
            }

            var created = missing.OrderBy(m => Convert.ToHexString(m.Fingerprint), StringComparer.Ordinal).Select(m => (m.Plan, Batch: new Batch
            {
                Id = Guid.CreateVersion7(),
                CompanyId = companyId,
                ProductId = m.Plan.ProductId,
                ReceiptDate = m.Plan.ReceiptDate,
                LotNo = m.Plan.LotNo,
                SupplierId = m.Plan.SupplierId,
                SourceDocumentKind = m.Plan.Source.Kind,
                SourceDocumentId = m.Plan.Source.Id,
                UnitCost = m.Plan.Cost?.UnitPrice,
                CostCurrency = m.Plan.Cost?.Currency,
                CostRate = m.Plan.Cost?.Rate,
                Fingerprint = m.Fingerprint,
                CreatedBy = actor.UserId,
            })).ToList();
            db.Batches.AddRange(created.Select(c => c.Batch));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                foreach (var (plan, batch) in created)
                {
                    found[plan.Key] = batch.Id;
                    db.Entry(batch).State = EntityState.Detached;
                }

                return found;
            }
            catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.BatchFingerprintIndex))
            {
                foreach (var (_, batch) in created)
                {
                    db.Entry(batch).State = EntityState.Detached;
                }

                if (round >= 3)
                {
                    // Other postings keep opening the same batches: start the whole attempt over rather than fail.
                    throw new RetryAttempt();
                }
            }
        }
    }

    /// <summary>
    /// Changes the balances, summed per key and in key order: an exit subtracts only where at least that much is there
    /// (one statement, so two exits can never both pass on the same goods), an entry adds to the balance or creates it.
    /// </summary>
    private async Task<PostingFailure?> ApplyBalancesAsync(
        PostingContext context,
        IReadOnlyList<PlannedLine> lines,
        Dictionary<string, Guid> batches,
        Func<PlannedLine, decimal, PostingFailure?>? shortfall,
        CancellationToken cancellationToken)
    {
        // Per key: the first line that takes from it answers for a shortfall (a line that only puts in has no source to name).
        var changes = new SortedDictionary<QuantKey, (decimal Out, decimal In, PlannedLine? Taker, Guid BranchId, BinKind Kind)>();
        foreach (var line in lines)
        {
            if (line.From is { } from)
            {
                var current = changes.GetValueOrDefault(from);
                changes[from] = (current.Out + line.Quantity, current.In, current.Taker ?? line, current.BranchId, current.Kind);
            }

            if (line.To is { } to)
            {
                var batchId = line.BatchId ?? batches[line.NewBatch!.Key];
                var bin = context.Bins[to.BinId];
                var key = new QuantKey(line.ProductId, to.BinId, batchId, to.ConditionId, to.Document);
                var current = changes.GetValueOrDefault(key);
                changes[key] = (current.Out, current.In + line.Quantity, current.Taker, bin.BranchId, bin.Kind);
            }
        }

        foreach (var (key, change) in changes)
        {
            var net = change.In - change.Out;
            if (net < 0 && !await TakeAsync(key, -net, cancellationToken))
            {
                var available = await AvailableAsync(key, cancellationToken);
                if (shortfall?.Invoke(change.Taker!, available) is { } failure)
                {
                    return failure;
                }

                throw new RetryAttempt();
            }

            if (net > 0)
            {
                await PutAsync(key, net, change.BranchId, change.Kind, cancellationToken);
            }
        }

        return null;
    }

    private async Task<bool> TakeAsync(QuantKey key, decimal quantity, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE inventory.StockQuants SET Quantity = Quantity - @q " + KeyFilter + " AND Quantity >= @q",
            [.. KeyParameters(key), QuantityParameter(quantity)],
            cancellationToken) == 1;

    private async Task PutAsync(QuantKey key, decimal quantity, Guid branchId, BinKind binKind, CancellationToken cancellationToken)
    {
        const string update = "UPDATE inventory.StockQuants SET Quantity = Quantity + @q " + KeyFilter + ";";
        var insert =
            update + " IF @@ROWCOUNT = 0 INSERT INTO inventory.StockQuants " +
            "(Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity) " +
            "VALUES (@id, @p, @b, @br, @bk, @bt, @c, @dk, @di, @q);";
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                insert,
                [
                    .. KeyParameters(key), QuantityParameter(quantity),
                    new SqlParameter("@id", SqlDbType.UniqueIdentifier) { Value = Guid.CreateVersion7() },
                    new SqlParameter("@br", SqlDbType.UniqueIdentifier) { Value = branchId },
                    new SqlParameter("@bk", SqlDbType.TinyInt) { Value = (byte)binKind },
                ],
                cancellationToken);
        }
        catch (SqlException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // A concurrent posting created the same balance first; add to it.
            await db.Database.ExecuteSqlRawAsync(update, [.. KeyParameters(key), QuantityParameter(quantity)], cancellationToken);
        }
    }

    private async Task<decimal> AvailableAsync(QuantKey key, CancellationToken cancellationToken) =>
        await db.StockQuants.AsNoTracking()
            .Where(q => q.ProductId == key.ProductId && q.BinId == key.BinId && q.BatchId == key.BatchId && q.ConditionId == key.ConditionId
                && q.DocumentKind == key.Document.Kind && q.DocumentId == key.Document.Id)
            .Select(q => (decimal?)q.Quantity)
            .SingleOrDefaultAsync(cancellationToken) ?? 0m;

    private const string KeyFilter =
        "WHERE ProductId = @p AND BinId = @b AND BatchId = @bt AND ConditionId = @c AND DocumentKind = @dk AND DocumentId = @di";

    private static SqlParameter[] KeyParameters(QuantKey key) =>
    [
        new("@p", SqlDbType.UniqueIdentifier) { Value = key.ProductId },
        new("@b", SqlDbType.UniqueIdentifier) { Value = key.BinId },
        new("@bt", SqlDbType.UniqueIdentifier) { Value = key.BatchId },
        new("@c", SqlDbType.UniqueIdentifier) { Value = key.ConditionId },
        new("@dk", SqlDbType.TinyInt) { Value = (byte)key.Document.Kind },
        new("@di", SqlDbType.UniqueIdentifier) { Value = key.Document.Id },
    ];

    private static SqlParameter QuantityParameter(decimal quantity) =>
        new("@q", SqlDbType.Decimal) { Precision = 18, Scale = 3, Value = quantity };

    private static StockMovement NewMovement(
        Guid movementId, Guid companyId, PostingContext context, PostingActor actor, MovementHeader header, IReadOnlyList<PlannedLine> lines,
        Dictionary<string, Guid> batches)
    {
        var movement = new StockMovement
        {
            Id = movementId,
            CompanyId = companyId,
            Kind = header.Kind,
            Reason = string.IsNullOrWhiteSpace(header.Reason) ? null : header.Reason,
            Note = string.IsNullOrWhiteSpace(header.Note) ? null : header.Note,
            PartyId = header.PartyId,
            DocumentKind = header.Document.Kind,
            DocumentId = header.Document.Id,
            IdempotencyKey = header.IdempotencyKey,
            RequestHash = header.IdempotencyKey is null ? null : header.RequestHash,
            ReversesMovementId = header.ReversesMovementId,
            BranchId = context.BranchId,
            ToBranchId = context.ToBranchId,
            CreatedBy = actor.UserId,
        };
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            movement.Lines.Add(new StockMovementLine
            {
                Id = Guid.CreateVersion7(),
                MovementId = movement.Id,
                LineNo = i + 1,
                ProductId = line.ProductId,
                Quantity = line.Quantity,
                EnteredUnitId = line.EnteredUnitId,
                EnteredQuantity = line.EnteredQuantity,
                FromBinId = line.From?.BinId,
                FromConditionId = line.From?.ConditionId,
                FromDocumentKind = line.From?.Document.Kind ?? DocumentKind.None,
                FromDocumentId = line.From?.Document.Id ?? Guid.Empty,
                ToBinId = line.To?.BinId,
                ToConditionId = line.To?.ConditionId,
                ToDocumentKind = line.To?.Document.Kind ?? DocumentKind.None,
                ToDocumentId = line.To?.Document.Id ?? Guid.Empty,
                BatchId = line.BatchId ?? batches[line.NewBatch!.Key],
                UnitPrice = line.Price?.UnitPrice,
                PriceCurrency = line.Price?.Currency,
                PriceRate = line.Price?.Rate,
            });
        }

        return movement;
    }

    /// <summary>The locations whose Gelenler the movement takes from (its own) or puts into (the receiving one of a transfer's receipt).</summary>
    private static List<Guid> IncomingOf(StockMovement movement, PostingContext context, HeldAllocations held)
    {
        bool IsIncoming(Guid? binId) => binId is { } id && held.Kinds.GetValueOrDefault(id) == BinKind.Incoming;
        var branches = new HashSet<Guid>();
        if (movement.Lines.Any(l => IsIncoming(l.FromBinId)))
        {
            branches.Add(context.BranchId);
        }

        if (movement.Lines.Any(l => IsIncoming(l.ToBinId)))
        {
            branches.Add(context.ToBranchId ?? context.BranchId);
        }

        return [.. branches];
    }

    /// <summary>
    /// Runs the after-commit hooks (17: live updates). The movement is committed by now, so a hook that fails or is
    /// cancelled (the caller went away) is logged and the posting is still answered as done.
    /// </summary>
    private async Task NotifyAsync(StockMovement movement, PostingContext context, HeldAllocations held, CancellationToken cancellationToken)
    {
        var posted = new StockPostedEvent(
            movement.Id,
            [.. movement.Lines.Select(l => l.ProductId).Distinct()],
            [.. movement.Lines.SelectMany(l => new[] { l.FromBinId, l.ToBinId }).OfType<Guid>().Distinct()],
            context.Branches,
            movement.Kind,
            held.Changed)
        {
            OrderBranchIds = [.. held.OrderBranches],
            IncomingBranchIds = movement.DocumentKind == DocumentKind.PutawayList ? [] : IncomingOf(movement, context, held),
        };
        notifications.Publish(movement.Kind == MovementKind.OpeningBalance ? LivePace.Bulk : LivePace.Normal);
        foreach (var handler in handlers)
        {
            try
            {
                await handler.HandleAsync(posted, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                logger.LogInformation("A stock posted handler was cancelled for movement {MovementId}; the movement stands.", movement.Id);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "A stock posted handler failed for movement {MovementId}; the movement stands.", movement.Id);
            }
        }
    }
}
