using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>
/// Turns a quote into orders (Siparişe çevir, ADR 0030) in two steps: what the order takes is written as pending; then the order is made
/// from that row, a candidate becomes a customer and the row is done. Whatever cuts the second step, it is gone again from its beginning
/// and gives the same order. Both hold the quote's row, so of one quote only one runs at a time.
/// </summary>
internal sealed partial class QuoteOrdering(
    CrmDbContext db, ICompanyDirectory company, IPartyDirectory parties, IPartyConversion conversion, ICustomerOrders orders,
    ILiveSignals live, ICurrentUser user, TimeProvider clock, ILogger<QuoteOrdering> logger)
{
    public const string NotSentMessage = "Teklif henüz gönderilmedi; önce gönderin.";
    public const string RevisionOpenMessage = "Açık bir revizyon taslağı var; önce gönderin ya da silin.";
    public const string GoneMessage = "Yarım kalan sipariş artık yok; teklifi yenileyin.";
    public const string NotCustomerMessage = "Cari artık müşteri ya da aday müşteri değil; önce cari kartında müşteri olarak işaretleyin.";

    /// <summary>An order that was cut before is completed first; when it cannot be, that is the answer and nothing new is begun.</summary>
    public async Task<QuoteOutcome> OrderAsync(Guid id, OrderQuoteRequest request, CancellationToken cancellationToken)
    {
        if (request.RowVersion is not { } version)
        {
            return QuoteOutcome.Invalid(new("rowVersion", QuoteActions.VersionRequiredMessage));
        }

        var clean = request with { Note = CrmRules.Clean(request.Note) };
        if ((CrmRules.CheckKey(clean.IdempotencyKey)
            ?? (clean.Note?.Length > QuoteLimits.OrderNote ? new("note", $"Not en fazla {QuoteLimits.OrderNote} karakter olabilir.") : null)) is { } wrong)
        {
            return QuoteOutcome.Invalid(wrong);
        }

        while (true)
        {
            var (outcome, pending) = await BeginAsync(id, clean, version, cancellationToken);
            if (pending is not { } toFinish)
            {
                return outcome!;
            }

            // Written: from here on a caller who hangs up stops nothing.
            var own = toFinish == IdOf(id, clean);
            var (finished, after) = await FinishAsync(id, toFinish, own);
            if (own || finished.Status != 200)
            {
                return finished;
            }

            if (after is null)
            {
                // Somebody else completed it in between, and may have done more: what the caller saw may not be so any more.
                return QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile);
            }

            // Completing the earlier one moved the quote on from what the caller read.
            version = after;
        }
    }

    /// <summary>"Tamamla": makes the order that was cut. One that is done already answers the quote.</summary>
    public async Task<QuoteOutcome> CompleteAsync(Guid id, Guid quoteOrderId) => (await FinishAsync(id, quoteOrderId, own: false)).Outcome;

    private static Guid IdOf(Guid quoteId, OrderQuoteRequest request) => CrmRules.IdOf("quote-order", quoteId, request.IdempotencyKey!);

    /// <summary>The first step: the pending row, or an earlier one to finish first, or the answer.</summary>
    private async Task<(QuoteOutcome? Outcome, Guid? Pending)> BeginAsync(Guid id, OrderQuoteRequest request, byte[] version, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var (orderId, hash) = (IdOf(id, request), QuoteOrderRules.HashOf(request));
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.LockQuoteAsync(id, companyId, cancellationToken) is not { } quote)
        {
            return (new(404), null);
        }

        if (await db.QuoteOrders.SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken) is { } before)
        {
            return !before.RequestHash.AsSpan().SequenceEqual(hash) ? (QuoteOutcome.Conflict(QuoteWriter.KeyReusedMessage, "idempotencyKey"), null)
                : before.State == QuoteOrderProgress.Done ? (new(200, id), null)
                : (null, orderId);
        }

        if (quote.CloseKind is not null)
        {
            return (QuoteOutcome.Conflict(QuoteActions.ClosedMessage), null);
        }

        var revision = await db.QuoteRevisions.Where(r => r.QuoteId == id).OrderByDescending(r => r.No).FirstAsync(cancellationToken);
        if (revision.SentAt is null)
        {
            return (QuoteOutcome.Conflict(revision.No == 1 ? NotSentMessage : RevisionOpenMessage), null);
        }

        if (RowVersions.IsStale(version, quote.RowVersion))
        {
            return (QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile), null);
        }

        if (await db.QuoteOrders.Where(o => o.QuoteId == id && o.State == QuoteOrderProgress.Pending).Select(o => (Guid?)o.Id).SingleOrDefaultAsync(cancellationToken) is { } earlier)
        {
            return (null, earlier);
        }

        var party = await parties.FindAsync(quote.PartyId, cancellationToken);
        if (party is not { IsCustomer: true } and not { IsCandidate: true })
        {
            return (QuoteOutcome.Invalid(new("partyId", NotCustomerMessage)), null);
        }

        var lines = await db.QuoteLines.AsNoTracking().Where(l => l.RevisionId == revision.Id).ToListAsync(cancellationToken);
        var (taken, problem) = QuoteOrderRules.Take(lines, await db.OpenQuantitiesAsync(lines, cancellationToken), request.Lines);
        if (problem is not null)
        {
            return (QuoteOutcome.Invalid(problem), null);
        }

        db.QuoteOrders.Add(new QuoteOrder
        {
            Id = orderId,
            QuoteId = id,
            RevisionId = revision.Id,
            RequestHash = hash,
            State = QuoteOrderProgress.Pending,
            BranchId = request.BranchId,
            DeliveryDate = request.DeliveryDate,
            Priority = request.Urgent ? OrderPriority.Urgent : OrderPriority.Normal,
            Note = QuoteOrderRules.NoteOf(quote.Code, revision.No, request.Note),
        });
        taken!.ForEach(l => l.QuoteOrderId = orderId);
        db.QuoteOrderLines.AddRange(taken);
        await SaveAsync(quote);
        await transaction.CommitAsync(CancellationToken.None);
        // No signal yet: the other screens would show an order that is cut while it is only being made. The second step tells in any case.
        return (null, orderId);
    }

    /// <summary>The second step. A refusal takes the pending row away, unless its order exists or only this caller may not make it.</summary>
    /// <param name="id">The quote.</param>
    /// <param name="quoteOrderId">The pending row.</param>
    /// <param name="own">The caller sent its form: a refusal names the lines of it. Otherwise it names the line in words.</param>
    /// <returns>With the version the quote has after it, when this call completed the row itself.</returns>
    private async Task<(QuoteOutcome Outcome, byte[]? Version)> FinishAsync(Guid id, Guid quoteOrderId, bool own)
    {
        try
        {
            return await TryFinishAsync(id, quoteOrderId, own);
        }
        catch
        {
            // The pending row stays, and a form just sent has told nobody of it yet.
            Tell(id);
            throw;
        }
    }

    private async Task<(QuoteOutcome Outcome, byte[]? Version)> TryFinishAsync(Guid id, Guid quoteOrderId, bool own)
    {
        var companyId = await company.GetCompanyIdAsync(CancellationToken.None);
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        if (await db.LockQuoteAsync(id, companyId, CancellationToken.None) is not { } quote)
        {
            return (new(404), null);
        }

        if (await db.QuoteOrders.SingleOrDefaultAsync(o => o.Id == quoteOrderId && o.QuoteId == id) is not { } row)
        {
            return (QuoteOutcome.Conflict(GoneMessage), null);
        }

        if (row.State == QuoteOrderProgress.Done)
        {
            return (new(200, id), null);
        }

        var lines = await db.QuoteOrderLines.Where(l => l.QuoteOrderId == row.Id).OrderBy(l => l.LineNo).ToListAsync();
        var result = await orders.CreateAsync(QuoteOrderRules.FormOf(row, lines, quote.PartyId));
        if (result.Order is not { } order)
        {
            var refusal = result.Refusal!;
            var words = own ? null : await InWordsAsync(refusal, lines);
            // Not for this caller, or not just now, is no reason to throw away what somebody else began.
            if (!refusal.OrderExists && (own || refusal.Status == 400))
            {
                db.QuoteOrderLines.RemoveRange(lines);
                db.QuoteOrders.Remove(row);
                await SaveAsync(quote);
                await transaction.CommitAsync();
            }

            // Also when the row stays: of a form just sent nobody has heard yet.
            Tell(id);
            return (own ? new(refusal.Status, id, new(refusal.Field ?? string.Empty, refusal.Message)) : new(refusal.Status == 403 ? 403 : 409, id, new(string.Empty, words!)), null);
        }

        var party = await conversion.MakeCustomerAsync(quote.PartyId);
        var made = party.Outcome == PartyConversionOutcome.Customer;
        if (!made)
        {
            // Its state was changed between the check and now. The order stands, so the quote says so.
            NotMadeCustomer(logger, quote.PartyId, order.Code, party.Outcome);
        }

        (row.State, row.OrderId, row.OrderCode) = (QuoteOrderProgress.Done, order.Id, order.Code);
        db.QuoteEvents.Add(new QuoteEvent
        {
            QuoteId = id,
            Kind = QuoteEventKind.Ordered,
            RevisionNo = await db.QuoteRevisions.Where(r => r.Id == row.RevisionId).Select(r => r.No).SingleAsync(),
            Note = made ? order.Code : $"{order.Code}; cari müşteri yapılamadı, cari kartını kontrol edin",
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.UserId,
        });
        await SaveAsync(quote);
        await transaction.CommitAsync();
        Tell(id);
        return (new(200, id), quote.RowVersion);
    }

    /// <summary>The refusal with the line it is about by its code or text: the caller has no form with that line.</summary>
    private async Task<string> InWordsAsync(CustomerOrderRefusal refusal, List<QuoteOrderLine> lines)
    {
        var place = LineField().Match(refusal.Field ?? string.Empty) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        var line = place >= 0 && place < lines.Count
            ? await db.QuoteLines.Where(l => l.Id == lines[place].LineId).Select(l => (l.Code ?? l.Description) + ": ").SingleAsync()
            : null;
        return $"Yarım kalan sipariş tamamlanamadı: {line}{refusal.Message}";
    }

    /// <summary>Saves with the quote's version moved: a window opened before must read again what is open.</summary>
    private async Task SaveAsync(Quote quote)
    {
        db.Entry(quote).State = EntityState.Modified;
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>At the end of the second step, also of a request that is refused or fails there: the quote has changed all the same.</summary>
    private void Tell(Guid id) => live.Publish(new LiveSignal(LiveTopic.Quotes, [], [], [], id));

    [GeneratedRegex(@"^lines\[(\d{1,6})\]")]
    private static partial Regex LineField();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Party {PartyId} of order {OrderCode} was not made a customer: {Outcome}.")]
    private static partial void NotMadeCustomer(ILogger logger, Guid partyId, string orderCode, PartyConversionOutcome outcome);
}
