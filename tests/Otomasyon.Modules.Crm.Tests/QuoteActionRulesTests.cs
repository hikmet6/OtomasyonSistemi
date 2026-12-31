using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes;

namespace Otomasyon.Modules.Crm.Tests;

public sealed class QuoteActionRulesTests
{
    private static readonly DateOnly Today = new(2027, 1, 15);

    private static QuoteLine Row(int no, QuoteLine? main = null, decimal? net = 5m) => new()
    {
        Id = Guid.NewGuid(), RevisionId = Guid.NewGuid(), LineNo = no, MainLineId = main?.Id, ProductId = Guid.NewGuid(), Code = $"K-{no}", Description = $"Satır {no}",
        BrandName = "SKF", Quantity = 10m, UnitId = Guid.NewGuid(), UnitName = "Adet", ListPrice = 10m, DiscountPercent = 50m, NetPrice = net, Currency = "USD",
        VatRate = 20m, DeliveryNote = "Stoktan", OrderProductId = Guid.NewGuid(),
    };

    [Fact]
    public void A_revision_is_sent_with_a_line_a_price_on_every_line_and_a_day_left()
    {
        var first = Row(1);
        var priced = Row(2);

        Assert.Null(QuoteRules.CheckSend(Today, [first, priced], Today));
        Assert.Null(QuoteRules.CheckSend(Today, [Row(1, net: 0m)], Today));
        Assert.Equal("validUntil", QuoteRules.CheckSend(Today.AddDays(-1), [first], Today)?.Field);
        Assert.Equal("lines", QuoteRules.CheckSend(Today, [], Today)?.Field);
        Assert.Equal("lines[1].netPrice", QuoteRules.CheckSend(Today, [first, Row(2, first), Row(3, net: null)], Today)?.Field);
        Assert.Equal("lines[1].alternatives[1].netPrice", QuoteRules.CheckSend(Today, [first, priced, Row(3, priced), Row(4, priced, net: null)], Today)?.Field);
    }

    [Fact]
    public void A_new_revision_takes_the_open_groups_with_their_open_quantity_and_everything_else_as_written()
    {
        var (gone, kept) = (Row(1), Row(3));
        QuoteLine[] lines = [gone, Row(2, gone), kept, Row(4, kept)];
        var revision = Guid.NewGuid();

        var copies = QuoteRules.OpenLines(lines, new Dictionary<Guid, decimal> { [gone.Id] = 0m, [kept.Id] = 4m }, revision);

        Assert.Equal([1, 2], copies.Select(l => l.LineNo));
        Assert.Equal([null, copies[0].Id], copies.Select(l => l.MainLineId));
        Assert.All(copies, l => Assert.Equal((revision, 4m), (l.RevisionId, l.Quantity)));
        Assert.Empty(copies.Select(l => l.Id).Intersect(lines.Select(l => l.Id)));
        Assert.Equal(lines[2..].Select(Said), copies.Select(Said));
        Assert.Equal(10m, kept.Quantity);
        Assert.Empty(QuoteRules.OpenLines(lines, new Dictionary<Guid, decimal> { [gone.Id] = 0m, [kept.Id] = 0m }, revision));

        static object Said(QuoteLine l) => (
            l.ProductId, l.Code, l.Description, l.BrandName, l.UnitId, l.UnitName, (l.ListPrice, l.DiscountPercent, l.NetPrice, l.Currency, l.VatRate), l.DeliveryNote, l.OrderProductId);
    }

    [Fact]
    public void A_quote_is_closed_as_lost_with_a_reason_or_as_closed_without_one()
    {
        Assert.Null(QuoteRules.CheckClose(new(QuoteCloseKind.Lost)));
        Assert.Null(QuoteRules.CheckClose(new(QuoteCloseKind.Lost, QuoteLossReason.Other, new string('n', QuoteLimits.Notes))));
        Assert.Null(QuoteRules.CheckClose(new(QuoteCloseKind.Closed, Note: "Vazgeçildi")));
        Assert.Equal("kind", QuoteRules.CheckClose(new(0))?.Field);
        Assert.Equal("lossReason", QuoteRules.CheckClose(new(QuoteCloseKind.Lost, (QuoteLossReason)9))?.Field);
        Assert.Equal("lossReason", QuoteRules.CheckClose(new(QuoteCloseKind.Closed, QuoteLossReason.Price))?.Field);
        Assert.Equal("note", QuoteRules.CheckClose(new(QuoteCloseKind.Lost, Note: new string('n', QuoteLimits.Notes + 1)))?.Field);
    }

    [Fact]
    public void A_request_is_the_same_only_from_the_same_user_for_the_same_version_with_the_same_words()
    {
        var user = Guid.NewGuid();
        byte[] version = [1, 2];
        var closing = new CloseQuoteRequest(QuoteCloseKind.Lost, QuoteLossReason.Price, "Not");
        var first = QuoteRules.HashOf(QuoteEventKind.Closed, user, version, closing);

        Assert.Equal(first, QuoteRules.HashOf(QuoteEventKind.Closed, user, [1, 2], closing with { }));
        Assert.All(
            new[]
            {
                QuoteRules.HashOf(QuoteEventKind.Reopened, user, version, closing),
                QuoteRules.HashOf(QuoteEventKind.Closed, Guid.NewGuid(), version, closing),
                QuoteRules.HashOf(QuoteEventKind.Closed, user, [1, 3], closing),
                QuoteRules.HashOf(QuoteEventKind.Closed, user, version, closing with { Note = "Başka" }),
                QuoteRules.HashOf(QuoteEventKind.Closed, user, version, closing with { LossReason = null }),
            },
            other => Assert.NotEqual(first, other));
    }
}
