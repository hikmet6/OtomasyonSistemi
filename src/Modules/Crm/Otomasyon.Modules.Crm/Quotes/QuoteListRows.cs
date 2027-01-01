using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>The filters of the quote list, of its counts and of its Excel file.</summary>
/// <param name="From">The first and, in <paramref name="To"/>, the last date of the quote.</param>
internal sealed record QuoteListFilter(
    string? Text = null, QuoteListState State = QuoteListState.All, Guid? PartyId = null, Guid? PreparedBy = null, DateOnly? From = null, DateOnly? To = null)
{
    public CrmProblem? Check() =>
        !Enum.IsDefined(State) ? new("state", "Süzgeç geçersiz; sayfayı yenileyip yeniden deneyin.")
        : ReportDays.Outside(From) ? new("from", ReportDays.RangeMessage)
        : ReportDays.Outside(To) ? new("to", ReportDays.RangeMessage)
        : From > To ? new("to", ReportDays.BackwardsMessage)
        : null;
}

/// <summary>A quote with the revision the list shows and what its status is made of, as the database counts it.</summary>
internal sealed class QuoteListRow
{
    public required Quote Quote { get; init; }

    public required QuoteRevision Revision { get; init; }

    public int? DraftNo { get; init; }

    public QuoteCloseKind? CloseKind { get; init; }

    /// <summary>Null when none was ever sent.</summary>
    public DateOnly? ValidUntil { get; init; }

    public bool HasOrders { get; init; }

    /// <summary>
    /// Orders took all of the revision; only ever true of a sent one and with <see cref="HasOrders"/>. To filter by: as a column the database works it out
    /// anew for every row, so whoever shows it asks <see cref="QuoteListRows.OrderedInFull"/>.
    /// </summary>
    public bool OrderedInFull { get; init; }

    public QuoteFacts Facts => new(CloseKind, ValidUntil, HasOrders, !OrderedInFull);
}

internal static class QuoteListRows
{
    // A binary comparison finds the letter ı itself, the other takes case and marks for nothing.
    private const string Exact = "Latin1_General_100_BIN2";
    private const string Folded = "Latin1_General_100_CI_AI";

    /// <summary>The quotes of the company under the filters, in no order.</summary>
    public static IQueryable<QuoteListRow> Of(CrmDbContext db, Guid companyId, QuoteListFilter filter, DateOnly today)
    {
        var rows = All(db, companyId);
        if (filter.PartyId is { } party)
        {
            rows = rows.Where(r => r.Quote.PartyId == party);
        }

        if (filter.PreparedBy is { } user)
        {
            rows = rows.Where(r => r.Quote.CreatedBy == user);
        }

        if (filter.From is { } from)
        {
            rows = rows.Where(r => r.Revision.QuoteDate >= from);
        }

        if (filter.To is { } to)
        {
            rows = rows.Where(r => r.Revision.QuoteDate <= to);
        }

        if (!string.IsNullOrWhiteSpace(filter.Text))
        {
            rows = Saying(rows, filter.Text);
        }

        return filter.State == QuoteListState.All ? rows : rows.Where(In(filter.State, today));
    }

    /// <summary>One page, the newest quote first. The number is the only one of its company, so the pages meet without a gap.</summary>
    public static IQueryable<QuoteListRow> Page(IQueryable<QuoteListRow> rows, int skip, int take) =>
        rows.OrderByDescending(r => r.Revision.QuoteDate).ThenByDescending(r => r.Quote.Code).Skip(skip).Take(take);

    /// <summary>
    /// The revisions nothing is open of: their orders took as much as their main lines hold. Of no line can more be ordered than is open
    /// (<see cref="QuoteOrderRules.Take"/>, under the quote's lock), and a sent line never changes, so the two sums say what
    /// <see cref="QuoteOpenQuantities"/> says line by line, at a fraction of the cost.
    /// </summary>
    public static IQueryable<Guid> OrderedInFull(CrmDbContext db)
    {
        var done = db.QuoteOrders.Where(o => o.State == QuoteOrderProgress.Done);
        return db.QuoteRevisions
            .Where(r => done.Any(o => o.RevisionId == r.Id)
                && db.QuoteLines.Where(l => l.RevisionId == r.Id && l.MainLineId == null).Sum(l => l.Quantity)
                    <= done.Where(o => o.RevisionId == r.Id).Join(db.QuoteOrderLines, o => o.Id, l => l.QuoteOrderId, (_, l) => l.Quantity).Sum())
            .Select(r => r.Id);
    }

    /// <summary>
    /// The rows with what their status needs. As in <see cref="QuoteReader"/> only what became an order counts, not one still pending.
    /// </summary>
    private static IQueryable<QuoteListRow> All(CrmDbContext db, Guid companyId)
    {
        var full = OrderedInFull(db);
        return
            from quote in db.Quotes.AsNoTracking()
            where quote.CompanyId == companyId
            from revision in db.QuoteRevisions.AsNoTracking()
            where revision.QuoteId == quote.Id
                && !db.QuoteRevisions.Any(o => o.QuoteId == quote.Id && o.SentAt != null && (revision.SentAt == null || o.No > revision.No))
            select new QuoteListRow
            {
                Quote = quote,
                Revision = revision,
                DraftNo = revision.SentAt == null ? null : db.QuoteRevisions.Where(o => o.QuoteId == quote.Id && o.SentAt == null).Select(o => (int?)o.No).FirstOrDefault(),
                CloseKind = quote.CloseKind,
                ValidUntil = revision.SentAt == null ? null : revision.ValidUntil,
                HasOrders = db.QuoteOrders.Any(o => o.QuoteId == quote.Id && o.State == QuoteOrderProgress.Done),
                OrderedInFull = full.Contains(revision.Id),
            };
    }

    /// <summary>The text in the number, the subject or the customer's title, as <see cref="SearchText"/> compares: case, marks and the Turkish i do not matter.</summary>
    private static IQueryable<QuoteListRow> Saying(IQueryable<QuoteListRow> rows, string typed)
    {
        // Only marks or invisible characters: nothing to look for, rather than every quote.
        var text = SearchText.Fold(typed);
        return text.Length == 0
            ? rows.Where(_ => false)
            : rows.Where(r => r.Quote.Code.Contains(text)
                || EF.Functions.Collate(EF.Functions.Collate(r.Quote.PartyTitle, Exact).Replace("ı", "I"), Folded).Contains(text)
                || EF.Functions.Collate(EF.Functions.Collate(r.Revision.Subject!, Exact).Replace("ı", "I"), Folded).Contains(text));
    }

    /// <summary>
    /// The quotes whose <see cref="QuoteStatuses.Of"/> is one of the state's (<see cref="QuoteListStates.StatusesOf"/>), in a form the
    /// database can compute; a test holds the two together over every combination of facts. Each state names only what it needs: one CASE
    /// for all of them makes the database add up the lines of every quote, ten times as slow.
    /// </summary>
    public static Expression<Func<QuoteListRow, bool>> In(QuoteListState state, DateOnly today) => state switch
    {
        QuoteListState.Draft => r => r.CloseKind == null && r.ValidUntil == null,
        QuoteListState.Sent => r => r.CloseKind == null && r.ValidUntil >= today && !r.HasOrders,
        QuoteListState.Expired => r => r.CloseKind == null && r.ValidUntil < today && !r.HasOrders,
        QuoteListState.PartlyOrdered => r => r.CloseKind == null && r.ValidUntil != null && r.HasOrders && !r.OrderedInFull,
        QuoteListState.Ordered => r => r.CloseKind == null && r.ValidUntil != null && r.OrderedInFull,
        QuoteListState.Lost => r => r.CloseKind == QuoteCloseKind.Lost,
        QuoteListState.Closed => r => r.CloseKind == QuoteCloseKind.Closed,
        QuoteListState.Open => r => r.CloseKind == null && !r.OrderedInFull,
        QuoteListState.All => r => true,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}
