using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountService
{
    /// <summary>A line checked against its card: base units, the condition it is counted in, and how it was typed.</summary>
    private sealed record CheckedLine(Guid ProductId, Guid ConditionId, decimal Quantity, Guid EnteredUnitId, decimal EnteredQuantity);

    /// <summary>
    /// Adds lines while counting, by anyone who counts at the location (two may count one shelf together). A line id the
    /// count already holds with the same body is the same line (a send repeated after a lost answer); with another body it
    /// conflicts. The count's row is taken first, so a finish waits for the lines being added or they find it finished.
    /// </summary>
    public async Task<(CountDetail? Value, OperationProblem? Problem)> AddLinesAsync(Guid id, AddCountLinesRequest request, CancellationToken cancellationToken)
    {
        var (count, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var inputs = request.Lines ?? [];
        if (inputs.Count == 0)
        {
            return (null, OperationProblem.Invalid("lines", "En az bir satır gönderin."));
        }

        if (inputs.Count > CountLimits.MaxLines)
        {
            return (null, OperationProblem.Invalid("lines", await LinesFullAsync(count!.BinId, cancellationToken)));
        }

        for (var i = 0; i < inputs.Count; i++)
        {
            if (inputs[i].LineId == Guid.Empty)
            {
                return (null, OperationProblem.Invalid($"lines[{i}].lineId", "Satır kimliği gerekli."));
            }

            if (inputs.Take(i).Any(l => l.LineId == inputs[i].LineId))
            {
                return (null, OperationProblem.Invalid($"lines[{i}].lineId", "Aynı satır kimliği iki kez gönderildi."));
            }
        }

        var (lines, invalid) = await CheckAsync(
            [.. inputs.Select(l => (l.ProductId, l.Quantity, l.UnitId, l.ConditionId, (Guid?)null))], i => $"lines[{i}].", cancellationToken);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var refused = await StepRetry.RunAsync<OperationProblem?>(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await HoldCountingAsync(count!.Id, cancellationToken))
            {
                return NotCounting;
            }

            var ids = inputs.Select(l => l.LineId).ToList();
            var existing = await db.CountLines.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, cancellationToken);
            var added = new List<CountLine>();
            for (var i = 0; i < inputs.Count; i++)
            {
                var line = lines![i];
                if (existing.TryGetValue(inputs[i].LineId, out var stored))
                {
                    if (stored.SessionId != id || !Same(stored, line))
                    {
                        return new OperationProblem(StatusCodes.Status409Conflict, CountRules.LineConflictMessage, $"lines[{i}].lineId");
                    }

                    continue;
                }

                added.Add(new CountLine
                {
                    Id = inputs[i].LineId,
                    SessionId = id,
                    ProductId = line.ProductId,
                    ConditionId = line.ConditionId,
                    Quantity = line.Quantity,
                    EnteredUnitId = line.EnteredUnitId,
                    EnteredQuantity = line.EnteredQuantity,
                });
            }

            if (added.Count > 0)
            {
                if (await db.CountLines.CountAsync(l => l.SessionId == id, cancellationToken) + added.Count > CountLimits.MaxLines)
                {
                    return OperationProblem.Invalid("lines", await LinesFullAsync(count!.BinId, cancellationToken));
                }

                db.CountLines.AddRange(added);
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return null;
        }, Busy, cancellationToken);

        return refused is null ? (await DetailOfAsync(id, cancellationToken), null) : (null, refused);
    }

    /// <summary>Changes a line's quantity, unit or condition while counting.</summary>
    public async Task<(CountDetail? Value, OperationProblem? Problem)> ChangeLineAsync(
        Guid id, Guid lineId, ChangeCountLineRequest request, CancellationToken cancellationToken)
    {
        var (count, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var stored = await db.CountLines.AsNoTracking().SingleOrDefaultAsync(l => l.Id == lineId && l.SessionId == id, cancellationToken);
        if (stored is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, CountRules.LineNotFoundMessage));
        }

        // A change that leaves the condition out keeps the one the line was counted in (review 12, M-1).
        var (lines, invalid) = await CheckAsync(
            [(stored.ProductId, request.Quantity, request.UnitId, request.ConditionId, stored.ConditionId)], _ => string.Empty, cancellationToken);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var refused = await StepRetry.RunAsync<OperationProblem?>(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await HoldCountingAsync(count!.Id, cancellationToken))
            {
                return NotCounting;
            }

            var line = lines![0];
            var changed = await db.CountLines.Where(l => l.Id == lineId && l.SessionId == id).ExecuteUpdateAsync(
                set => set
                    .SetProperty(l => l.ConditionId, line.ConditionId)
                    .SetProperty(l => l.Quantity, line.Quantity)
                    .SetProperty(l => l.EnteredUnitId, line.EnteredUnitId)
                    .SetProperty(l => l.EnteredQuantity, line.EnteredQuantity)
                    .SetProperty(l => l.UpdatedAt, clock.GetUtcNow())
                    .SetProperty(l => l.UpdatedBy, user.UserId),
                cancellationToken);
            if (changed == 0)
            {
                return new OperationProblem(StatusCodes.Status404NotFound, CountRules.LineNotFoundMessage);
            }

            await transaction.CommitAsync(cancellationToken);
            return null;
        }, Busy, cancellationToken);

        return refused is null ? (await DetailOfAsync(id, cancellationToken), null) : (null, refused);
    }

    /// <summary>Removes a line while counting; a line already gone is answered the same, so a repeated tap is harmless.</summary>
    public async Task<(CountDetail? Value, OperationProblem? Problem)> DeleteLineAsync(Guid id, Guid lineId, CancellationToken cancellationToken)
    {
        var (count, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var refused = await StepRetry.RunAsync<OperationProblem?>(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await HoldCountingAsync(count!.Id, cancellationToken))
            {
                return NotCounting;
            }

            await db.CountLines.Where(l => l.Id == lineId && l.SessionId == id).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }, Busy, cancellationToken);

        return refused is null ? (await DetailOfAsync(id, cancellationToken), null) : (null, refused);
    }

    /// <summary>
    /// Takes the count's row for the transaction while it is counting (false when it is not): lines change only under it,
    /// and finishing takes it too, so the two never cross.
    /// </summary>
    private async Task<bool> HoldCountingAsync(Guid id, CancellationToken cancellationToken) =>
        await db.CountSessions.Where(c => c.Id == id && c.Status == CountStatus.Counting).ExecuteUpdateAsync(
            set => set.SetProperty(c => c.UpdatedAt, clock.GetUtcNow()).SetProperty(c => c.UpdatedBy, user.UserId),
            cancellationToken) == 1;

    private static OperationProblem NotCounting => new(StatusCodes.Status409Conflict, CountRules.NotCountingMessage, "count");

    /// <summary>What a step answers that lost every attempt to a deadlock.</summary>
    private static OperationProblem Busy => new(StatusCodes.Status409Conflict, StockPosting.BusyMessage);

    private static bool Same(CountLine stored, CheckedLine line) =>
        stored.ProductId == line.ProductId && stored.ConditionId == line.ConditionId && stored.Quantity == line.Quantity
        && stored.EnteredUnitId == line.EnteredUnitId && stored.EnteredQuantity == line.EnteredQuantity;

    /// <summary>
    /// Checks lines against their cards, as a stock entry would: the card exists (404) and is not serial-tracked; the unit
    /// is the card's; the quantity converts to whole base units unless they allow fractions, with at most three decimals;
    /// the condition only on a card that tracks it, and there it must be named (or <c>Kept</c>, the stored line's, on a
    /// change): a blind count never guesses it, since a wrong default would rebook good stock (review 12, M-1); an untracked
    /// card is Belirtilmemiş; a passive card may be counted (10-S5).
    /// </summary>
    private async Task<(List<CheckedLine>? Lines, OperationProblem? Problem)> CheckAsync(
        IReadOnlyList<(Guid ProductId, decimal Quantity, Guid? UnitId, Guid? ConditionId, Guid? Kept)> inputs,
        Func<int, string> prefix,
        CancellationToken cancellationToken)
    {
        var products = await catalog.FindManyAsync([.. inputs.Select(l => l.ProductId).Distinct()], cancellationToken);
        var conditions = (await db.StorageConditions.AsNoTracking().ToListAsync(cancellationToken)).Select(StorageConditionWriter.ToInfo).ToList();
        // The other units of the batch's cards in one read (review 12, platform M5), not one read per card and unit.
        var otherUnits = inputs.Where(l => l.UnitId is { } u && products.TryGetValue(l.ProductId, out var p) && u != p.BaseUnitId)
            .Select(l => l.ProductId).Distinct().ToList();
        var factors = otherUnits.Count == 0
            ? new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>()
            : await catalog.GetUnitFactorsAsync(otherUnits, cancellationToken);
        var checkedLines = new List<CheckedLine>(inputs.Count);
        for (var i = 0; i < inputs.Count; i++)
        {
            var (productId, quantity, unitId, conditionId, kept) = inputs[i];
            string Field(string name) => prefix(i) + name;

            if (!products.TryGetValue(productId, out var product))
            {
                return (null, new OperationProblem(StatusCodes.Status404NotFound, "Stok kartı bulunamadı.", Field("productId")));
            }

            if (product.TrackingType == TrackingType.Serial)
            {
                return (null, OperationProblem.Invalid(Field("productId"), StockPosting.SerialMessage));
            }

            if (StockQuantityRules.Check(quantity) is { } wrongQuantity)
            {
                return (null, OperationProblem.Invalid(Field("quantity"), wrongQuantity));
            }

            var unit = unitId ?? product.BaseUnitId;
            var factor = 1m;
            if (unit != product.BaseUnitId)
            {
                if (!factors.TryGetValue(product.Id, out var units) || !units.TryGetValue(unit, out var found))
                {
                    return (null, OperationProblem.Invalid(Field("unitId"), "Bu ürün bu birimi kullanmıyor."));
                }

                factor = found;
            }

            var (inBase, conversion) = StockQuantityRules.ToBase(quantity, factor, product.BaseUnitAllowsFraction);
            if (conversion is not null)
            {
                return (null, OperationProblem.Invalid(Field("quantity"), conversion));
            }

            var named = product.TracksStorageCondition ? conditionId ?? kept : conditionId;
            var condition = product.TracksStorageCondition && named is null
                ? ConditionChoice.Refused(CountRules.ConditionRequiredMessage)
                : StorageConditionRules.ForEntry(product.TracksStorageCondition, named, conditions);
            if (condition.Problem is { } wrongCondition)
            {
                return (null, OperationProblem.Invalid(Field("conditionId"), wrongCondition));
            }

            checkedLines.Add(new CheckedLine(product.Id, condition.Id!.Value, inBase, unit, quantity));
        }

        return (checkedLines, null);
    }
}
