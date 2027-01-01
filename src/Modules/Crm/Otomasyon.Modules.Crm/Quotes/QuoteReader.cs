using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>
/// Reads the quotes of the company as the screens show them. Each answer is read in one snapshot: a save in between would pair the
/// customer or the lines of one moment with the version of another, and the next save would write the old ones back unnoticed.
/// </summary>
internal sealed class QuoteReader(
    CrmDbContext db, SnapshotReads<CrmDbContext> snapshot, ICompanyDirectory company, IUserDirectory users, IProductCatalog catalog,
    ICustomerOrders customerOrders, TimeProvider clock)
{
    /// <summary>The quote with its current revision; null when the company has none with this id.</summary>
    public Task<QuoteDetail?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(() => ReadAsync(id, cancellationToken), cancellationToken);

    public Task<QuoteRevisionInfo?> FindRevisionAsync(Guid id, int no, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(() => ReadRevisionAsync(id, no, cancellationToken), cancellationToken);

    private async Task<QuoteDetail?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        if (await db.Quotes.AsNoTracking().SingleOrDefaultAsync(q => q.Id == id && q.CompanyId == companyId, cancellationToken) is not { } quote)
        {
            return null;
        }

        var revisions = await db.QuoteRevisions.AsNoTracking().Where(r => r.QuoteId == id).OrderBy(r => r.No).ToListAsync(cancellationToken);
        var events = await db.QuoteEvents.AsNoTracking().Where(e => e.QuoteId == id).OrderBy(e => e.Id).ToListAsync(cancellationToken);
        var orders = await db.QuoteOrders.AsNoTracking().Where(o => o.QuoteId == id).OrderBy(o => o.CreatedAt).ThenBy(o => o.Id).ToListAsync(cancellationToken);
        var names = await NamesAsync(
            [quote.CreatedBy, quote.ClosedBy, .. revisions.Select(r => r.SentBy), .. events.Select(e => e.CreatedBy), .. orders.Select(o => o.CreatedBy)], cancellationToken);

        var (current, valid) = (revisions[^1], revisions.LastOrDefault(r => r.SentAt is not null));
        var orderLines = (await db.QuoteOrderLines.AsNoTracking().Where(l => db.QuoteOrders.Any(o => o.Id == l.QuoteOrderId && o.QuoteId == id))
            .OrderBy(l => l.LineNo).ToListAsync(cancellationToken)).ToLookup(l => l.QuoteOrderId);
        // The status counts what became an order; one still pending has taken its part, but is none yet.
        var done = orders.Where(o => o.State == QuoteOrderProgress.Done).ToList();
        var facts = new QuoteFacts(quote.CloseKind, valid?.ValidUntil, done.Count > 0, valid is null || await HasOpenAsync(valid.Id, done.SelectMany(o => orderLines[o.Id])));
        var today = IstanbulTime.DayOf(clock.GetUtcNow());

        return new QuoteDetail(
            quote.Id, quote.Code, quote.PartyId, quote.PartyTitle, QuoteStatuses.Of(facts, today), QuoteStatuses.IsExpired(facts, today),
            valid is not null && current.SentAt is null ? current.No : null, valid is null && quote.CloseKind is null,
            quote.CloseKind, quote.LossReason, quote.CloseNote, quote.ClosedAt, NameOf(quote.ClosedBy, names),
            quote.CreatedAt, NameOf(quote.CreatedBy, names),
            await ToInfoAsync(current, current == valid, names, cancellationToken),
            [.. revisions.Select(r => new QuoteRevisionHead(r.No, r.QuoteDate, r.ValidUntil, r.SentAt, NameOf(r.SentBy, names)))],
            [.. events.Select(e => new QuoteEventInfo(e.Kind, e.CreatedAt, NameOf(e.CreatedBy, names), e.RevisionNo, e.Note, e.CloseKind, e.LossReason))],
            quote.RowVersion)
        {
            Orders = await OrdersAsync(),
        };

        async Task<bool> HasOpenAsync(Guid revisionId, IEnumerable<QuoteOrderLine> ordered)
        {
            var quantities = await db.QuoteLines.Where(l => l.RevisionId == revisionId).Select(l => new QuoteLineQuantity(l.Id, l.MainLineId, l.Quantity)).ToListAsync(cancellationToken);
            return QuoteOpenQuantities.Of(quantities, ordered.Select(l => new QuoteOrderedQuantity(l.LineId, l.Quantity))).Values.Any(open => open > 0m);
        }

        async Task<IReadOnlyList<QuoteOrderInfo>> OrdersAsync()
        {
            var ordered = orderLines.SelectMany(o => o).Select(l => l.LineId).Distinct().ToList();
            var texts = await db.QuoteLines.Where(l => ordered.Contains(l.Id))
                .Select(l => new { l.Id, l.Code, l.Description, l.UnitName }).ToDictionaryAsync(l => l.Id, cancellationToken);
            var states = await customerOrders.FindStatesAsync([.. orders.Select(o => o.OrderId).OfType<Guid>()], cancellationToken);
            return
            [
                .. orders.Select(o => new QuoteOrderInfo(
                    o.Id, revisions.Single(r => r.Id == o.RevisionId).No, StateOf(o, states), o.OrderId, o.OrderCode, o.BranchId, o.DeliveryDate,
                    o.Priority == OrderPriority.Urgent, o.Note, o.CreatedAt, NameOf(o.CreatedBy, names),
                    [.. orderLines[o.Id].Select(l => new QuoteOrderLineInfo(l.LineId, l.ProductId, l.Quantity, l.UnitPrice, l.Currency)
                    {
                        Code = texts[l.LineId].Code, Description = texts[l.LineId].Description, UnitName = texts[l.LineId].UnitName,
                    })])),
            ];
        }
    }

    private static QuoteOrderState StateOf(QuoteOrder order, IReadOnlyDictionary<Guid, CustomerOrderState> states) =>
        order.OrderId is not { } id ? QuoteOrderState.Pending
        : states.GetValueOrDefault(id)?.Standing switch
        {
            CustomerOrderStanding.Closed => QuoteOrderState.Closed,
            CustomerOrderStanding.Cancelled => QuoteOrderState.Cancelled,
            _ => QuoteOrderState.Open,
        };

    private async Task<QuoteRevisionInfo?> ReadRevisionAsync(Guid id, int no, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var revision = await db.QuoteRevisions.AsNoTracking()
            .Where(r => r.QuoteId == id && r.No == no && db.Quotes.Any(q => q.Id == id && q.CompanyId == companyId))
            .SingleOrDefaultAsync(cancellationToken);
        if (revision is null)
        {
            return null;
        }

        var valid = revision.SentAt is not null && !await db.QuoteRevisions.AnyAsync(r => r.QuoteId == id && r.No > no && r.SentAt != null, cancellationToken);
        return await ToInfoAsync(revision, valid, await NamesAsync([revision.SentBy], cancellationToken), cancellationToken);
    }

    /// <param name="valid">The last one sent, the only one whose lines are open.</param>
    private async Task<QuoteRevisionInfo> ToInfoAsync(QuoteRevision revision, bool valid, IReadOnlyDictionary<Guid, UserReference> names, CancellationToken cancellationToken)
    {
        var lines = await db.QuoteLines.AsNoTracking().Where(l => l.RevisionId == revision.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        var open = await db.OpenQuantitiesAsync(lines, cancellationToken);
        var cards = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId ?? l.OrderProductId).OfType<Guid>().Distinct()], cancellationToken);
        var alternatives = lines.Where(l => l.MainLineId is not null).ToLookup(l => l.MainLineId!.Value);

        QuoteLineInfo Info(QuoteLine line) => new(
            line.Id, line.ProductId, line.Code, line.Description, line.BrandName, line.Quantity, line.UnitId, line.UnitName,
            line.ListPrice, line.DiscountPercent, line.NetPrice, line.Currency, line.VatRate, line.DeliveryNote, line.OrderProductId,
            (line.ProductId ?? line.OrderProductId) is { } card && cards.GetValueOrDefault(card) is { IsActive: false },
            [.. alternatives[line.Id].Select(Info)])
        {
            OpenQuantity = valid && line.MainLineId is null ? open[line.Id] : null,
            OrderProductCode = line.OrderProductId is { } tied ? cards.GetValueOrDefault(tied)?.InternalCode : null,
            DiscountSource = line.DiscountSource,
            DiscountSourceText = line.DiscountSourceText,
        };

        return new QuoteRevisionInfo(
            revision.QuoteId, revision.No, revision.QuoteDate, revision.ValidUntil, revision.ContactId, revision.ContactName, revision.Subject,
            revision.PaymentTerms, revision.DeliveryTerms, revision.Notes, revision.InternalNote, revision.ShowDiscount,
            revision.InfoRateUsd, revision.InfoRateEur, revision.SentAt, NameOf(revision.SentBy, names),
            [.. lines.Where(l => l.MainLineId is null).Select(Info)], revision.RowVersion);
    }

    private Task<IReadOnlyDictionary<Guid, UserReference>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken) =>
        users.FindManyAsync([.. ids.OfType<Guid>().Distinct()], cancellationToken);

    private static string? NameOf(Guid? user, IReadOnlyDictionary<Guid, UserReference> names) =>
        user is { } known && names.TryGetValue(known, out var found) ? found.FullName : null;
}
