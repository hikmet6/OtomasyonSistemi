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

    public bool HasOpen { get; init; }

    public QuoteFacts Facts => new(CloseKind, ValidUntil, HasOrders, HasOpen);
}

internal static class QuoteListRows
{
    // A binary comparison finds the letter ı itself, the other takes case and marks for nothing.
    private const string Exact = "Latin1_General_100_BIN2";
    private const string Folded = "Latin1_General_100_CI_AI";

    /// <summary>
    /// <see cref="QuoteStatuses.Of"/> in a form the database can compute, to filter and count by; what is shown comes from that rule
    /// itself. A test holds the two together over every combination of facts.
    /// </summary>
    public static Expression<Func<QuoteListRow, QuoteStatus>> StatusOn(DateOnly today) => r =>
        r.CloseKind == QuoteCloseKind.Lost ? QuoteStatus.Lost
        : r.CloseKind != null ? QuoteStatus.Closed
        : r.ValidUntil == null ? QuoteStatus.Draft
        : r.HasOrders ? r.HasOpen ? QuoteStatus.PartlyOrdered : QuoteStatus.Ordered
        : r.ValidUntil < today ? QuoteStatus.Expired
        : QuoteStatus.Sent;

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

    /// <summary>
    /// The rows with what their status needs. The open quantity is <see cref="QuoteOpenQuantities"/> in SQL, and as in
    /// <see cref="QuoteReader"/> only what became an order counts, not one still pending.
    /// </summary>
    private static IQueryable<QuoteListRow> All(CrmDbContext db, Guid companyId) =>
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
            HasOpen = db.QuoteLines.Any(main => main.RevisionId == revision.Id && main.MainLineId == null
                && main.Quantity > (from taken in db.QuoteOrderLines
                                    join order in db.QuoteOrders on taken.QuoteOrderId equals order.Id
                                    join line in db.QuoteLines on taken.LineId equals line.Id
                                    where order.State == QuoteOrderProgress.Done && (line.Id == main.Id || line.MainLineId == main.Id)
                                    select taken.Quantity).Sum()),
        };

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

    private static Expression<Func<QuoteListRow, bool>> In(QuoteListState state, DateOnly today)
    {
        var status = StatusOn(today);
        List<QuoteStatus> shown = [.. QuoteListStates.StatusesOf(state)];
        return Expression.Lambda<Func<QuoteListRow, bool>>(
            Expression.Call(Expression.Constant(shown), nameof(List<>.Contains), null, status.Body), status.Parameters);
    }
}
