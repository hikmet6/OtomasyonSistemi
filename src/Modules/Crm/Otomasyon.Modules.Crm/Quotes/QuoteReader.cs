using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>
/// Reads the quotes of the company as the screens show them. Each answer is read in one snapshot: a save in between would pair the
/// customer or the lines of one moment with the version of another, and the next save would write the old ones back unnoticed.
/// </summary>
internal sealed class QuoteReader(
    CrmDbContext db, SnapshotReads<CrmDbContext> snapshot, ICompanyDirectory company, IUserDirectory users, IProductCatalog catalog, TimeProvider clock)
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
        var names = await NamesAsync([quote.CreatedBy, quote.ClosedBy, .. revisions.Select(r => r.SentBy), .. events.Select(e => e.CreatedBy)], cancellationToken);

        var (current, valid) = (revisions[^1], revisions.LastOrDefault(r => r.SentAt is not null));
        // No orders are made of quotes yet, so everything of the valid revision is open.
        var facts = new QuoteFacts(quote.CloseKind, valid?.ValidUntil, HasOrders: false, HasOpenQuantity: true);
        var today = IstanbulTime.DayOf(clock.GetUtcNow());

        return new QuoteDetail(
            quote.Id, quote.Code, quote.PartyId, quote.PartyTitle, QuoteStatuses.Of(facts, today), QuoteStatuses.IsExpired(facts, today),
            valid is not null && current.SentAt is null ? current.No : null, valid is null && quote.CloseKind is null,
            quote.CloseKind, quote.LossReason, quote.CloseNote, quote.ClosedAt, NameOf(quote.ClosedBy, names),
            quote.CreatedAt, NameOf(quote.CreatedBy, names),
            await ToInfoAsync(current, names, cancellationToken),
            [.. revisions.Select(r => new QuoteRevisionHead(r.No, r.QuoteDate, r.ValidUntil, r.SentAt, NameOf(r.SentBy, names)))],
            [.. events.Select(e => new QuoteEventInfo(e.Kind, e.CreatedAt, NameOf(e.CreatedBy, names), e.RevisionNo, e.Note, e.CloseKind, e.LossReason))],
            quote.RowVersion);
    }

    private async Task<QuoteRevisionInfo?> ReadRevisionAsync(Guid id, int no, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var revision = await db.QuoteRevisions.AsNoTracking()
            .Where(r => r.QuoteId == id && r.No == no && db.Quotes.Any(q => q.Id == id && q.CompanyId == companyId))
            .SingleOrDefaultAsync(cancellationToken);
        return revision is null ? null : await ToInfoAsync(revision, await NamesAsync([revision.SentBy], cancellationToken), cancellationToken);
    }

    private async Task<QuoteRevisionInfo> ToInfoAsync(QuoteRevision revision, IReadOnlyDictionary<Guid, UserReference> names, CancellationToken cancellationToken)
    {
        var lines = await db.QuoteLines.AsNoTracking().Where(l => l.RevisionId == revision.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        var cards = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId).OfType<Guid>().Distinct()], cancellationToken);
        var alternatives = lines.Where(l => l.MainLineId is not null).ToLookup(l => l.MainLineId!.Value);

        QuoteLineInfo Info(QuoteLine line) => new(
            line.Id, line.ProductId, line.Code, line.Description, line.BrandName, line.Quantity, line.UnitId, line.UnitName,
            line.ListPrice, line.DiscountPercent, line.NetPrice, line.Currency, line.VatRate, line.DeliveryNote, line.OrderProductId,
            line.ProductId is { } card && cards.GetValueOrDefault(card) is { IsActive: false },
            [.. alternatives[line.Id].Select(Info)]);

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
