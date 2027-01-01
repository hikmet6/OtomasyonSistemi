using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>The quote list (Teklifler), page by page, and the counts of a company card.</summary>
internal sealed class QuoteListReader(
    CrmDbContext db, SnapshotReads<CrmDbContext> snapshot, ICompanyDirectory company, IUserDirectory users, TimeProvider clock)
{
    private readonly DateOnly today = IstanbulTime.DayOf(clock.GetUtcNow());

    public Task<QuoteListPage> ReadAsync(QuoteListFilter filter, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(async () =>
        {
            var items = await PageAsync(filter, skip, take, cancellationToken);
            return new QuoteListPage(items, await (await RowsAsync(filter, cancellationToken)).CountAsync(cancellationToken));
        }, cancellationToken);

    /// <summary>One page without the count; whoever reads several holds the snapshot. The newest quote comes first.</summary>
    public async Task<IReadOnlyList<QuoteListItem>> PageAsync(QuoteListFilter filter, int skip, int take, CancellationToken cancellationToken)
    {
        // First which quotes, then what they say: read at once, the database would look up the orders of every row it skips.
        var page = await QuoteListRows.Page(await RowsAsync(filter, cancellationToken), skip, take).Select(r => r.Quote.Id).ToListAsync(cancellationToken);
        var rows = (await (await RowsAsync(new(), cancellationToken)).Where(r => page.Contains(r.Quote.Id))
            .Select(r => new
            {
                r.Quote.Id, r.Quote.Code, r.Quote.PartyId, r.Quote.PartyTitle, r.Quote.LossReason, r.Quote.CreatedBy,
                RevisionId = r.Revision.Id, r.Revision.No, r.Revision.QuoteDate, Until = r.Revision.ValidUntil, r.Revision.Subject,
                r.DraftNo, r.CloseKind, r.ValidUntil, r.HasOrders,
            }).ToListAsync(cancellationToken)).OrderBy(r => page.IndexOf(r.Id)).ToList();

        var revisions = rows.Select(r => r.RevisionId).ToList();
        var full = await QuoteListRows.OrderedInFull(db).Where(id => revisions.Contains(id)).ToListAsync(cancellationToken);
        var lines = (await db.QuoteLines.AsNoTracking().Where(l => revisions.Contains(l.RevisionId) && l.MainLineId == null && l.NetPrice != null)
            .Select(l => new { l.RevisionId, l.Quantity, l.ListPrice, l.NetPrice, l.Currency, l.VatRate }).ToListAsync(cancellationToken)).ToLookup(l => l.RevisionId);
        var names = await users.FindManyAsync([.. rows.Select(r => r.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);

        return
        [
            .. rows.Select(r =>
            {
                var facts = new QuoteFacts(r.CloseKind, r.ValidUntil, r.HasOrders, !full.Contains(r.RevisionId));
                var totals = QuoteMath.Totals(lines[r.RevisionId].Select(l => new QuoteAmountLine(l.Quantity, l.ListPrice, l.NetPrice, l.Currency, l.VatRate)));
                return new QuoteListItem(
                    r.Id, r.Code, r.No, r.QuoteDate, r.Until, r.PartyId, r.PartyTitle, r.Subject, QuoteStatuses.Of(facts, today), QuoteStatuses.IsExpired(facts, today),
                    r.DraftNo, r.LossReason, r.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null,
                    [.. totals.Select(t => new QuoteAmount(t.Currency, t.Base, t.Grand))]);
            }),
        ];
    }

    public Task<IReadOnlyList<QuoteStatusCount>> CountAsync(Guid partyId, CancellationToken cancellationToken) =>
        snapshot.ReadAsync<IReadOnlyList<QuoteStatusCount>>(async () =>
        {
            var rows = await RowsAsync(new(PartyId: partyId), cancellationToken);
            var facts = await rows.Select(r => new { r.Revision.Id, r.CloseKind, r.ValidUntil, r.HasOrders }).ToListAsync(cancellationToken);
            var full = (await rows.Where(r => r.OrderedInFull).Select(r => r.Revision.Id).ToListAsync(cancellationToken)).ToHashSet();
            return [.. facts.CountBy(f => QuoteStatuses.Of(new(f.CloseKind, f.ValidUntil, f.HasOrders, !full.Contains(f.Id)), today)).OrderBy(c => c.Key).Select(c => new QuoteStatusCount(c.Key, c.Value))];
        }, cancellationToken);

    /// <summary>Who wrote a quote, by name.</summary>
    public async Task<IReadOnlyList<QuotePreparer>> PreparersAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var ids = await db.Quotes.Where(q => q.CompanyId == companyId && q.CreatedBy != null).Select(q => q.CreatedBy!.Value).Distinct().ToListAsync(cancellationToken);
        var names = await users.FindManyAsync(ids, cancellationToken);
        return [.. ids.Where(names.ContainsKey).Select(id => new QuotePreparer(id, names[id].FullName)).OrderBy(p => SearchText.Fold(p.Name), StringComparer.Ordinal).ThenBy(p => p.Id)];
    }

    private async Task<IQueryable<QuoteListRow>> RowsAsync(QuoteListFilter filter, CancellationToken cancellationToken) =>
        QuoteListRows.Of(db, await company.GetCompanyIdAsync(cancellationToken), filter, today);
}
