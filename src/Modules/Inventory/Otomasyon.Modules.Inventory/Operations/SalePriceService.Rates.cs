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
    /// caller read it (409), in that currency and without another rate (400); (5) one correction a line that holds the rate and no
    /// price, all in one write. The same form sent again finds its own corrections and writes nothing.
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

    /// <summary>The rate of each currency: every one is there, foreign, named once and used, and every line has the rate of its currency.</summary>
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

        var seen = new HashSet<(Guid, string)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var currency = CurrencyRules.Normalize(lines[i].Currency);
            var message = string.IsNullOrWhiteSpace(lines[i].Currency) ? SalePriceRules.CurrencyMissingMessage
                : currency == CurrencyRules.Default ? SalePriceRules.LiraRateMessage
                : !rates.ContainsKey(currency) ? $"{currency} için kur yazın."
                : !seen.Add((lines[i].ProductId, currency)) ? SalePriceRules.RateTwiceMessage
                : null;
            if (message is not null)
            {
                return (null, OperationProblem.Invalid($"lines[{i}].productId", message));
            }
        }

        for (var i = 0; i < sent.Count; i++)
        {
            if (!seen.Any(s => s.Item2 == CurrencyRules.Normalize(sent[i].Currency)))
            {
                return (null, OperationProblem.Invalid($"rates[{i}].rate", SalePriceRules.RateUnusedMessage));
            }
        }

        return (rates, null);
    }

    /// <summary>One attempt: reads the prices as they stand, checks every line, then adds all the rates in one write.</summary>
    private async Task<(Guid[] Written, OperationProblem? Problem)> AddRatesAsync(
        Guid movementId, SetSlipRatesRequest request, Dictionary<string, decimal> rates, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var prices = await SalePriceReader.ReadAsync(db, catalog, [movementId], cancellationToken);
        var wantedOf = request.Lines!.ToLookup(l => l.ProductId, l => CurrencyRules.Normalize(l.Currency));
        var writes = new List<(Guid ProductId, SaleProductPrice Price, SaleRate Standing)>();
        var sentBefore = false;
        for (var i = 0; i < request.Lines!.Count; i++)
        {
            var line = request.Lines[i];
            if (!prices.TryGetValue((movementId, line.ProductId), out var price))
            {
                return Refused(i, SalePriceRules.NotOnSlipMessage);
            }

            if (IsWrittenHere(price, line.Sequence, [.. wantedOf[line.ProductId]], rates))
            {
                sentBefore = true;
                continue;
            }

            if (price.Current.Sequence != line.Sequence)
            {
                return ([], Stale());
            }

            var currency = CurrencyRules.Normalize(line.Currency);
            if (price.Rates.FirstOrDefault(r => r.Currency == currency) is not { } standing)
            {
                return Refused(i, $"Bu ürünün {currency} fiyatı yok.");
            }

            var rate = rates[currency];
            if (standing.Rate == rate)
            {
                continue;
            }

            if (!request.Replace && standing.Standing.Any(r => r is not null && r != rate))
            {
                return Refused(i, SalePriceRules.HasRateMessage);
            }

            writes.Add((line.ProductId, price, standing));
        }

        // Part of it stands already: the lines were not written together, so this is not the same form sent again.
        if (sentBefore && writes.Count > 0)
        {
            return ([], Stale());
        }

        if (writes.Count > 0)
        {
            var companyId = await company.GetCompanyIdAsync(cancellationToken);
            db.SalePriceCorrections.AddRange(writes.GroupBy(w => w.ProductId).SelectMany(g => g.Select((w, i) =>
                RateAlone(companyId, movementId, w.ProductId, w.Price.Current.Sequence + 1 + i, w.Standing, rates[w.Standing.Currency], note: null))));
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        return ([.. writes.Select(w => w.ProductId).Distinct()], null);

        static (Guid[], OperationProblem?) Refused(int line, string message) => ([], OperationProblem.Invalid($"lines[{line}].productId", message));
    }

    /// <summary>
    /// Whether everything written to the product after <paramref name="seen"/> is what this form writes, by the same caller, and all of it
    /// stands: the answer was lost.
    /// </summary>
    private bool IsWrittenHere(SaleProductPrice price, int seen, IReadOnlyCollection<string> currencies, Dictionary<string, decimal> rates)
    {
        var since = price.Corrections.Where(c => c.Sequence > seen).ToList();
        return since.Count > 0
            && since.All(c => c.RateOnly && c.CreatedBy == user.UserId && currencies.Contains(c.Currency) && c.Rate == rates[c.Currency])
            && since.DistinctBy(c => c.Currency).Count() == since.Count
            && currencies.All(c => price.Rates.Any(r => r.Currency == c && r.Rate == rates[c]));
    }
}
