using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>What "Kur gir" wrote, for the live signal: the cards that got a rate (none when it was all there) and the location.</summary>
internal sealed record SlipRatesWritten(Guid[] ProductIds, Guid BranchId);

/// <summary>"Kur gir" of a delivery slip: the rate of the invoice's day, written after the delivery to its foreign prices.</summary>
internal sealed partial class SalePriceService
{
    /// <summary>
    /// Writes the rates: (1) the form itself (400); (2) the slip (404) where the caller operates (403), not reversed (400); (3) the
    /// permission to change a written price (403), for a price without a rate is written already; (4) every line is still as the
    /// caller read it (409) and may take the rate alone (400); (5) one correction a line with the price that stands, all in one
    /// write. The same form sent again finds its own corrections and writes nothing.
    /// </summary>
    public async Task<(SlipRatesWritten? Value, OperationProblem? Problem)> WriteRatesAsync(
        Guid noteId, SetSlipRatesRequest request, CancellationToken cancellationToken)
    {
        var (rates, wrong) = CheckRates(request);
        if (wrong is not null)
        {
            return (null, wrong);
        }

        var movementId = await db.DeliveryNotes.AsNoTracking().Where(n => n.Id == noteId).Select(n => (Guid?)n.MovementId).SingleOrDefaultAsync(cancellationToken);
        if (movementId is not { } id)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, DeliveryNoteService.NotFoundMessage));
        }

        var (movement, problem) = await MovementAsync(id, access.CanOperateAsync, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (movement!.Reversed)
        {
            return (null, OperationProblem.Invalid("movementId", SalePriceRules.ReversedMessage));
        }

        if (!SalePriceRules.MayWrite(hasPrice: true, await operations.MayAsync(InventoryPermissions.PriceView), await operations.MayAsync(InventoryPermissions.PriceChange)))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, SalePriceRules.ChangeForbiddenMessage));
        }

        // A sequence somebody took meanwhile is looked at again: it may be this very form, sent twice at once.
        var (written, refused) = await StepRetry.RunAsync<(Guid[] Written, OperationProblem? Problem)>(
            db, () => AddRatesAsync(id, request, rates!, cancellationToken), ([], Stale()), cancellationToken,
            startsOver: e => e is DbUpdateException update && ApiProblems.IsUniqueViolation(update, SaleModel.PriceSequenceIndex));
        return refused is not null ? (null, refused) : (new SlipRatesWritten(written, movement.BranchId), null);
    }

    private static OperationProblem Stale() => new(StatusCodes.Status409Conflict, SalePriceRules.StaleMessage, "sequence");

    /// <summary>The rate of each currency; every one is there, foreign and named once, and so is every product.</summary>
    private static (Dictionary<string, decimal>? Rates, OperationProblem? Problem) CheckRates(SetSlipRatesRequest request)
    {
        if (request.Rates is not { Count: > 0 } sent)
        {
            return (null, OperationProblem.Invalid("rates", SalePriceRules.RateRequiredMessage));
        }

        if (request.Lines is not { Count: > 0 } lines)
        {
            return (null, OperationProblem.Invalid("lines", SalePriceRules.NoRateLinesMessage));
        }

        var rates = new Dictionary<string, decimal>(StringComparer.Ordinal);
        for (var i = 0; i < sent.Count; i++)
        {
            var currency = CurrencyRules.Normalize(sent[i].Currency);
            if (sent[i].Rate is not { } rate)
            {
                return (null, OperationProblem.Invalid($"rates[{i}].rate", SalePriceRules.RateRequiredMessage));
            }

            if (CurrencyRules.Check(0, currency, rate) is { } wrong)
            {
                return (null, OperationProblem.Invalid($"rates[{i}].{wrong.Field}", wrong.Message));
            }

            if (!rates.TryAdd(currency, rate))
            {
                return (null, OperationProblem.Invalid($"rates[{i}].currency", SalePriceRules.RateTwiceMessage));
            }
        }

        var seen = new HashSet<Guid>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!seen.Add(lines[i].ProductId))
            {
                return (null, OperationProblem.Invalid($"lines[{i}].productId", SalePriceRules.RateTwiceMessage));
            }
        }

        return (rates, null);
    }

    /// <summary>One attempt: reads the prices as they stand, checks every line, then adds all the corrections in one write.</summary>
    private async Task<(Guid[] Written, OperationProblem? Problem)> AddRatesAsync(
        Guid movementId, SetSlipRatesRequest request, Dictionary<string, decimal> rates, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var prices = await SalePriceReader.ReadAsync(db, catalog, [movementId], cancellationToken);
        var writes = new List<(Guid ProductId, SaleProductPrice Price, decimal Rate)>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var sentBefore = false;
        for (var i = 0; i < request.Lines!.Count; i++)
        {
            var line = request.Lines[i];
            if (!prices.TryGetValue((movementId, line.ProductId), out var price))
            {
                return Refused(i, SalePriceRules.NotOnSlipMessage);
            }

            var current = price.Current;
            var currency = CurrencyRules.Normalize(current.Currency);
            decimal? wanted = rates.TryGetValue(currency, out var rate) ? rate : null;
            if (wanted is not null && IsWrittenHere(price, line.Sequence, rate))
            {
                sentBefore = true;
                used.Add(currency);
                continue;
            }

            if (current.Sequence != line.Sequence)
            {
                return ([], Stale());
            }

            if (current.UnitPrice is not { } unitPrice)
            {
                return Refused(i, SalePriceRules.NoSinglePriceMessage);
            }

            if (wanted is null)
            {
                return Refused(i, currency == CurrencyRules.Default ? "TL fiyatına kur yazılmaz." : $"{currency} için kur yazın.");
            }

            used.Add(currency);
            if (current.Rate == wanted)
            {
                continue;
            }

            if (current.Rate is not null && !request.Replace)
            {
                return Refused(i, SalePriceRules.HasRateMessage);
            }

            if (!KeepsAmount(price, unitPrice))
            {
                return Refused(i, SalePriceRules.AmountMovesMessage);
            }

            writes.Add((line.ProductId, price, rate));
        }

        // Part of it stands already: the lines were not written together, so this is not the same form sent again.
        if (sentBefore && writes.Count > 0)
        {
            return ([], Stale());
        }

        for (var i = 0; i < request.Rates!.Count; i++)
        {
            if (!used.Contains(CurrencyRules.Normalize(request.Rates[i].Currency)))
            {
                return ([], OperationProblem.Invalid($"rates[{i}].rate", SalePriceRules.RateUnusedMessage));
            }
        }

        if (writes.Count > 0)
        {
            var factors = await SplitFactorsAsync(movementId, [.. writes.Where(w => w.Price.Corrections.Count == 0).Select(w => w.ProductId)], cancellationToken);
            var companyId = await company.GetCompanyIdAsync(cancellationToken);
            db.SalePriceCorrections.AddRange(writes.Select(w => Correction(
                companyId, movementId, w.ProductId, w.Price.Current,
                w.Price.Current with { Currency = CurrencyRules.Normalize(w.Price.Current.Currency), Rate = w.Rate },
                w.Price.Corrections.Count > 0 ? w.Price.Corrections[^1].EnteredFactor : factors.GetValueOrDefault(w.ProductId),
                note: null)));
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        return ([.. writes.Select(w => w.ProductId)], null);

        static (Guid[], OperationProblem?) Refused(int line, string message) => ([], OperationProblem.Invalid($"lines[{line}].productId", message));
    }

    /// <summary>Whether a rate alone leaves the money of the sale as it is; once it was corrected, the price per base unit is what counts already.</summary>
    public static bool KeepsAmount(SaleProductPrice price, decimal unitPrice) =>
        price.Corrections.Count > 0 || SalePriceRules.KeepsAmount(price.Written, unitPrice);

    /// <summary>Whether the correction after <paramref name="seen"/> is what this form writes and the caller wrote it: the answer was lost.</summary>
    private bool IsWrittenHere(SaleProductPrice price, int seen, decimal rate) =>
        price.Corrections is [.., var last] && last.Sequence == seen + 1 && last.Rate == rate && last.CreatedBy == user.UserId
        && last.UnitPrice == last.PreviousUnitPrice && last.Currency == last.PreviousCurrency && last.PreviousRate != rate;

    /// <summary><see cref="SplitFactor"/> of several products of a movement, in a fixed number of reads.</summary>
    private async Task<Dictionary<Guid, decimal?>> SplitFactorsAsync(Guid movementId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var split = await db.StockMovementLines.AsNoTracking()
            .Where(l => l.MovementId == movementId && productIds.Contains(l.ProductId) && l.EnteredUnitId != null && (l.EnteredQuantity == null || l.EnteredQuantity == 0))
            .Select(l => new { l.ProductId, UnitId = l.EnteredUnitId!.Value }).Distinct().ToListAsync(cancellationToken);
        if (split.Count == 0)
        {
            return [];
        }

        // The base unit is not among the factors; it needs none.
        var units = await catalog.GetUnitFactorsAsync([.. split.Select(s => s.ProductId).Distinct()], cancellationToken);
        var products = await catalog.FindManyAsync([.. split.Select(s => s.ProductId).Distinct()], cancellationToken);
        return split.Where(s => products.GetValueOrDefault(s.ProductId)?.BaseUnitId != s.UnitId).GroupBy(s => s.ProductId).ToDictionary(
            g => g.Key,
            g => g.ToList() is [var only] && units.GetValueOrDefault(g.Key) is { } of && of.TryGetValue(only.UnitId, out var factor) ? factor : (decimal?)null);
    }
}
