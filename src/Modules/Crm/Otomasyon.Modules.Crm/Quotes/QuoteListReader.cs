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
        // The number is the only one of its company, so the pages meet without a gap.
        var rows = await (await RowsAsync(filter, cancellationToken))
            .OrderByDescending(r => r.Revision.QuoteDate).ThenByDescending(r => r.Quote.Code).Skip(skip).Take(take)
            .Select(r => new
            {
                r.Quote.Id, r.Quote.Code, r.Quote.PartyId, r.Quote.PartyTitle, r.Quote.LossReason, r.Quote.CreatedBy,
                RevisionId = r.Revision.Id, r.Revision.No, r.Revision.QuoteDate, Until = r.Revision.ValidUntil, r.Revision.Subject,
                r.DraftNo, r.CloseKind, r.ValidUntil, r.HasOrders, r.HasOpen,
            }).ToListAsync(cancellationToken);

        var revisions = rows.Select(r => r.RevisionId).ToList();
        var lines = (await db.QuoteLines.AsNoTracking().Where(l => revisions.Contains(l.RevisionId) && l.MainLineId == null && l.NetPrice != null)
            .Select(l => new { l.RevisionId, l.Quantity, l.ListPrice, l.NetPrice, l.Currency, l.VatRate }).ToListAsync(cancellationToken)).ToLookup(l => l.RevisionId);
        var names = await users.FindManyAsync([.. rows.Select(r => r.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);

        return
        [
            .. rows.Select(r =>
            {
                var facts = new QuoteFacts(r.CloseKind, r.ValidUntil, r.HasOrders, r.HasOpen);
                var totals = QuoteMath.Totals(lines[r.RevisionId].Select(l => new QuoteAmountLine(l.Quantity, l.ListPrice, l.NetPrice, l.Currency, l.VatRate)));
                return new QuoteListItem(
                    r.Id, r.Code, r.No, r.QuoteDate, r.Until, r.PartyId, r.PartyTitle, r.Subject, QuoteStatuses.Of(facts, today), QuoteStatuses.IsExpired(facts, today),
                    r.DraftNo, r.LossReason, r.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null,
                    [.. totals.Select(t => new QuoteAmount(t.Currency, t.Base, t.Grand))]);
            }),
        ];
    }

    public async Task<IReadOnlyList<QuoteStatusCount>> CountAsync(Guid partyId, CancellationToken cancellationToken) =>
        [.. (await (await RowsAsync(new(PartyId: partyId), cancellationToken)).GroupBy(QuoteListRows.StatusOn(today))
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken)).OrderBy(g => g.Key).Select(g => new QuoteStatusCount(g.Key, g.Count))];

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
