using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Crm.Tests;

/// <summary>What of a quote's lines may go into one order (CRM-07).</summary>
public sealed class QuoteOrderRulesTests
{
    private static readonly Guid Unit = Guid.NewGuid();

    private static QuoteLine Row(QuoteLine? main = null, decimal quantity = 10m, decimal net = 5m, string currency = "USD") => new()
    {
        Id = Guid.NewGuid(), MainLineId = main?.Id, ProductId = Guid.NewGuid(), Quantity = quantity, UnitId = Unit, NetPrice = net, Currency = currency,
        Description = "Satır",
    };

    private static (List<QuoteOrderLine>? Taken, CrmProblem? Problem) Take(QuoteLine[] lines, QuoteOrderedQuantity[] ordered, params OrderQuoteLine[] chosen) =>
        QuoteOrderRules.Take(lines, QuoteOpenQuantities.Of([.. lines.Select(l => new QuoteLineQuantity(l.Id, l.MainLineId, l.Quantity))], ordered), chosen);

    private static string? Refused(QuoteLine[] lines, params OrderQuoteLine[] chosen)
    {
        var (taken, problem) = Take(lines, [], chosen);
        Assert.Null(taken);
        return problem!.Field;
    }

    [Fact]
    public void A_line_is_taken_in_its_unit_at_its_net_price_and_in_the_order_it_was_chosen()
    {
        var (first, second) = (Row(), Row(quantity: 2.5m, net: 0m, currency: "TRY"));
        var other = Row(first, net: 4.1234m, currency: "EUR");

        var (taken, problem) = Take([first, other, second], [], new(second.Id, 2.5m), new(other.Id, 3m));

        Assert.Null(problem);
        Assert.Equal(
            [(1, second.Id, second.ProductId!.Value, Unit, 2.5m, 0m, "TRY"), (2, other.Id, other.ProductId!.Value, Unit, 3m, 4.1234m, "EUR")],
            taken!.Select(l => (l.LineNo, l.LineId, l.ProductId, l.UnitId, l.Quantity, l.UnitPrice, l.Currency)));
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(6.001, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1.0001, false)]
    public void Of_a_group_at_most_what_no_order_took_of_any_member_is_taken(decimal quantity, bool fits)
    {
        var main = Row();
        var other = Row(main);
        QuoteOrderedQuantity[] ordered = [new(main.Id, 1m), new(other.Id, 3m)];

        foreach (var member in new[] { main, other })
        {
            var (taken, problem) = Take([main, other], ordered, new OrderQuoteLine(member.Id, quantity));
            Assert.Equal((fits, fits ? null : "lines[0].quantity"), (taken is not null, problem?.Field));
        }
    }

    [Fact]
    public void Nothing_unknown_twice_of_a_group_or_without_a_card_is_taken()
    {
        var main = Row();
        var other = Row(main);
        var text = Row();
        text.ProductId = null;
        QuoteLine[] lines = [main, other, text];

        Assert.Equal("lines", Refused(lines));
        Assert.Equal("lines", QuoteOrderRules.Take(lines, new Dictionary<Guid, decimal>(), null).Problem?.Field);
        Assert.Equal("lines", Refused(lines, new OrderQuoteLine(main.Id, 1m), null!));
        Assert.Equal("lines[1].lineId", Refused(lines, new(main.Id, 1m), new(Guid.NewGuid(), 1m)));
        Assert.Equal("lines[1].lineId", Refused(lines, new(main.Id, 1m), new(other.Id, 1m)));
        Assert.Equal("lines[1].lineId", Refused(lines, new(main.Id, 1m), new(main.Id, 1m)));
        Assert.Equal("lines[1].productId", Refused(lines, new(main.Id, 1m), new(text.Id, 1m)));

        text.OrderProductId = Guid.NewGuid();
        Assert.Equal(text.OrderProductId, Assert.Single(Take(lines, [], new OrderQuoteLine(text.Id, 1m)).Taken!).ProductId);
    }

    /// <summary>An order has one row per product with one price: only equal lines may meet there.</summary>
    [Fact]
    public void The_same_card_twice_goes_only_at_one_price_per_one_unit()
    {
        var (first, same) = (Row(), Row());
        (same.ProductId, same.OrderProductId) = (null, first.ProductId);
        OrderQuoteLine[] both = [new(first.Id, 1m), new(same.Id, 2m)];

        Assert.Equal([1m, 2m], Take([first, same], [], both).Taken!.Select(l => l.Quantity));

        foreach (var change in new Action<QuoteLine>[] { l => l.NetPrice = 5.0001m, l => l.Currency = "EUR", l => l.UnitId = Guid.NewGuid() })
        {
            var other = same.Copy();
            change(other);
            var (_, problem) = Take([first, other], [], both);
            Assert.Equal(new CrmProblem("lines[1].lineId", "Aynı kart iki satırda farklı fiyatla seçildi; ayrı siparişlere çevirin."), problem);
        }
    }

    [Fact]
    public void The_order_is_built_from_the_stored_rows_without_a_rate()
    {
        var order = new QuoteOrder
        {
            Id = Guid.NewGuid(), BranchId = Guid.NewGuid(), DeliveryDate = new(2027, 2, 1), Priority = OrderPriority.Urgent, Note = QuoteOrderRules.NoteOf("TK-000001", 2, "Acele"),
        };
        QuoteOrderLine[] lines =
        [
            new() { LineNo = 2, LineId = Guid.NewGuid(), ProductId = Guid.NewGuid(), UnitId = Unit, Quantity = 2m, UnitPrice = 7m, Currency = "EUR" },
            new() { LineNo = 1, LineId = Guid.NewGuid(), ProductId = Guid.NewGuid(), UnitId = Unit, Quantity = 1m, UnitPrice = 5m, Currency = "TRY" },
        ];
        var party = Guid.NewGuid();

        var form = QuoteOrderRules.FormOf(order, lines, party);

        Assert.Equal(
            (order.BranchId, party, order.DeliveryDate, OrderPriority.Urgent, "Teklif TK-000001 / R2 – Acele", true),
            (form.BranchId, form.PartyId, form.DeliveryDate, form.Priority, form.Note, form.AcceptsCandidate));
        Assert.Equal(
            [new(lines[1].ProductId, 1m, Unit, UnitPrice: 5m, Currency: "TRY"), new OperationLine(lines[0].ProductId, 2m, Unit, UnitPrice: 7m, Currency: "EUR")],
            form.Lines);
        Assert.Equal(form.IdempotencyKey, QuoteOrderRules.FormOf(order, lines, party).IdempotencyKey);
        Assert.InRange(form.IdempotencyKey.Length, 32, 64);
        Assert.Equal("Teklif TK-000001 / R2", QuoteOrderRules.NoteOf("TK-000001", 2, null));
        Assert.True(QuoteOrderRules.NoteOf("TK-1234567890", 100, new string('n', QuoteLimits.OrderNote)).Length <= OrderLimits.NoteLength);
    }

    [Fact]
    public void A_form_is_the_same_only_with_the_same_words()
    {
        var line = new OrderQuoteLine(Guid.NewGuid(), 1m);
        var form = new OrderQuoteRequest("a", [1], Guid.NewGuid(), [line], new(2027, 1, 5), Note: "Not");
        var first = QuoteOrderRules.HashOf(form);

        Assert.Equal(first, QuoteOrderRules.HashOf(form with { IdempotencyKey = "b", RowVersion = [2], Lines = [line with { Quantity = 1.000m }] }));
        Assert.All(
            new[]
            {
                form with { BranchId = Guid.NewGuid() }, form with { Lines = [line with { Quantity = 2m }] }, form with { Lines = [line, line] }, form with { Lines = null },
                form with { DeliveryDate = null }, form with { Urgent = true }, form with { Note = null }, form with { Lines = [null!] },
            },
            other => Assert.NotEqual(first, QuoteOrderRules.HashOf(other)));
    }
}
