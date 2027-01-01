using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Tests;

public sealed class QuoteListRulesTests
{
    private static readonly DateOnly Today = new(2027, 1, 15);

    /// <summary>What the database filters and counts by is the one rule of the status, whatever the facts are.</summary>
    [Fact]
    public void The_status_of_the_database_is_that_of_the_rule_over_every_combination_of_facts()
    {
        var status = QuoteListRows.StatusOn(Today).Compile();
        var seen = new HashSet<QuoteStatus>();
        foreach (var closed in new QuoteCloseKind?[] { null, QuoteCloseKind.Lost, QuoteCloseKind.Closed })
        {
            foreach (var until in new DateOnly?[] { null, Today.AddDays(-1), Today, Today.AddDays(1) })
            {
                foreach (var (ordered, open) in new[] { (false, false), (false, true), (true, false), (true, true) })
                {
                    var row = new QuoteListRow { Quote = new Quote(), Revision = new QuoteRevision(), CloseKind = closed, ValidUntil = until, HasOrders = ordered, HasOpen = open };
                    var expected = QuoteStatuses.Of(row.Facts, Today);

                    Assert.True(expected == status(row), $"{row.Facts}: {expected}, not {status(row)}");
                    seen.Add(expected);
                }
            }
        }

        Assert.Equal(Enum.GetValues<QuoteStatus>().Length, seen.Count);
    }

    [Fact]
    public void Every_status_has_a_state_of_its_own_and_open_is_what_is_neither_closed_nor_ordered()
    {
        Assert.Equal(Enum.GetValues<QuoteStatus>(), QuoteListStates.StatusesOf(QuoteListState.All));
        Assert.All(Enum.GetValues<QuoteStatus>(), s => Assert.Equal([s], QuoteListStates.StatusesOf(Enum.Parse<QuoteListState>(s.ToString()))));
        Assert.Equal(
            Enum.GetValues<QuoteStatus>().Except([QuoteStatus.Ordered, QuoteStatus.Lost, QuoteStatus.Closed]), QuoteListStates.StatusesOf(QuoteListState.Open));
    }

    [Fact]
    public void A_filter_that_cannot_be_is_refused_at_its_field()
    {
        Assert.Null(new QuoteListFilter("x", QuoteListState.Open, From: Today, To: Today).Check());
        Assert.Equal("state", new QuoteListFilter(State: (QuoteListState)55).Check()?.Field);
        Assert.Equal("from", new QuoteListFilter(From: new DateOnly(1999, 12, 31)).Check()?.Field);
        Assert.Equal(new("to", ReportDays.BackwardsMessage), new QuoteListFilter(From: Today, To: Today.AddDays(-1)).Check());
    }
}
