using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Tests;

public sealed class QuoteStatusTests
{
    private static readonly DateOnly Today = new(2027, 1, 15);

    /// <summary>Day is the last valid day of the valid revision, counted from today; null when none was ever sent.</summary>
    [Theory]
    [InlineData(null, null, false, true, QuoteStatus.Draft, false)]
    [InlineData(null, null, false, false, QuoteStatus.Draft, false)] // an empty draft has nothing open, yet nothing was ordered
    [InlineData(null, null, true, false, QuoteStatus.Draft, false)] // cannot happen; without a sent revision it is a draft whatever else is said
    [InlineData(null, 0, false, true, QuoteStatus.Sent, false)] // valid through its last day
    [InlineData(null, 5, false, true, QuoteStatus.Sent, false)]
    [InlineData(null, -1, false, true, QuoteStatus.Expired, true)]
    [InlineData(null, 5, true, true, QuoteStatus.PartlyOrdered, false)]
    [InlineData(null, -1, true, true, QuoteStatus.PartlyOrdered, true)] // plus the mark
    [InlineData(null, 5, true, false, QuoteStatus.Ordered, false)]
    [InlineData(null, -1, true, false, QuoteStatus.Ordered, false)]
    [InlineData(null, 5, false, false, QuoteStatus.Sent, false)] // nothing is open, yet nothing was ordered either
    [InlineData(null, -1, false, false, QuoteStatus.Expired, true)]
    [InlineData(QuoteCloseKind.Lost, null, false, true, QuoteStatus.Lost, false)]
    [InlineData(QuoteCloseKind.Lost, 5, true, false, QuoteStatus.Lost, false)] // closed goes before ordered
    [InlineData(QuoteCloseKind.Lost, -1, true, false, QuoteStatus.Lost, false)]
    [InlineData(QuoteCloseKind.Lost, -1, true, true, QuoteStatus.Lost, false)]
    [InlineData(QuoteCloseKind.Closed, -1, false, true, QuoteStatus.Closed, false)]
    [InlineData(QuoteCloseKind.Closed, 5, true, false, QuoteStatus.Closed, false)]
    public void The_status_follows_from_the_facts(QuoteCloseKind? closed, int? day, bool ordered, bool open, QuoteStatus status, bool expired)
    {
        var facts = new QuoteFacts(closed, day is { } days ? Today.AddDays(days) : null, ordered, open);

        Assert.Equal((status, expired), (QuoteStatuses.Of(facts, Today), QuoteStatuses.IsExpired(facts, Today)));
    }
}
