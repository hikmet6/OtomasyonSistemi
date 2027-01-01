using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.IntegrationTests;

/// <summary>What typing does to a line of a quote (CRM-04), and where the messages of a refused save go.</summary>
public sealed class QuoteLineModelTests
{
    private static readonly QuoteUnit Piece = new(Guid.NewGuid(), "Adet", 1m);
    private static readonly QuoteUnit Box = new(Guid.NewGuid(), "Kutu", 10m);
    private static readonly QuoteUnit Thousand = new(Guid.NewGuid(), "Koli", 1000m);
    private static readonly QuoteCard Card = new(Guid.NewGuid(), "RLM-1", "6204 2RS", "SKF", true, [Piece, Box], 100m, "USD");

    [Fact]
    public void The_percent_and_the_net_price_follow_each_other_and_a_changed_list_price_keeps_the_percent()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        Assert.Equal((100m, null, 100m, "USD", Piece.Id), (line.ListPrice, line.DiscountPercent, line.NetPrice, line.Currency, line.UnitId));

        line.SetDiscount(15m);
        Assert.Equal(85m, line.NetPrice);
        line.SetNetPrice(80m);
        Assert.Equal((20m, 80m), (line.DiscountPercent, line.NetPrice));
        line.SetListPrice(200m);
        Assert.Equal((20m, 160m), (line.DiscountPercent, line.NetPrice));
        line.SetDiscount(null);
        Assert.Equal(200m, line.NetPrice);
        line.SetListPrice(null);
        Assert.Equal((null, 200m), (line.DiscountPercent, line.NetPrice));
    }

    [Fact]
    public void A_net_price_typed_first_stands_when_the_list_price_comes()
    {
        var line = new QuoteLineModel("TRY", 20m);
        line.SetNetPrice(75m);
        line.SetListPrice(100m);
        Assert.Equal((25m, 75m), (line.DiscountPercent, line.NetPrice));
    }

    [Fact]
    public void A_net_price_above_the_list_price_is_said_at_its_box_and_counts_in_no_total()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        line.SetNetPrice(120m);
        Assert.NotNull(line.ErrorOf("netPrice"));
        Assert.Null(line.Amount(2m));

        line.SetListPrice(150m); // the price was right, the list price was not
        Assert.Equal((20m, 120m, null), (line.DiscountPercent, line.NetPrice, line.ErrorOf("netPrice")));
        Assert.Equal(240m, line.Amount(2m));
    }

    /// <summary>Numbers beyond every limit are refused at their box, and nothing is worked out with them.</summary>
    [Fact]
    public void Numbers_beyond_the_limits_overflow_nothing()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        line.SetListPrice(decimal.MaxValue);
        Assert.NotNull(line.ErrorOf("listPrice"));
        line.SetNetPrice(decimal.MaxValue);
        line.SetDiscount(decimal.MaxValue);
        line.SetDiscount(decimal.MinValue);
        line.Quantity = decimal.MaxValue;
        line.SetUnit(Box);
        Assert.Null(line.Amount(line.Quantity));
    }

    /// <summary>The percent of its prices gives 0,9999 back: opening and saving leaves them as they are.</summary>
    [Fact]
    public void A_loaded_line_is_not_worked_out_again()
    {
        var line = new QuoteLineModel(Stored(list: 3m, percent: 66.67m, net: 1m));
        line.SetListPrice(3m);
        line.SetDiscount(66.67m);
        line.SetNetPrice(1m);
        Assert.Equal((3m, 66.67m, 1m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
    }

    [Fact]
    public void Another_unit_takes_the_prices_along_and_keeps_the_percent()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        var same = line.AddAlternative(Card with { Id = Guid.NewGuid(), ListPrice = 50m });
        var none = line.AddAlternative(Card with { Id = Guid.NewGuid(), Units = [Piece], ListPrice = null, Currency = null });
        var text = line.AddAlternative("Muadil");
        Assert.Equal(("USD", 20m), (none.Currency, text.VatRate));
        line.SetDiscount(10m);
        text.SetNetPrice(40m);

        line.SetUnit(Box);
        Assert.Equal((1000m, 10m, 900m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
        Assert.Equal((500m, 400m), (same.ListPrice, text.NetPrice)); // free text is counted as the card of its main line
        Assert.Contains("Kutu", none.ErrorOf("productId")!, StringComparison.Ordinal);

        line.SetUnit(Piece);
        Assert.Equal((100m, 90m, null), (line.ListPrice, line.NetPrice, none.ErrorOf("productId")));
        Assert.Equal(40m, text.NetPrice);
    }

    /// <summary>3,00 at a net of 1,00 is 66,67 %, which alone would give 9,999 for ten.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_net_price_that_leads_is_the_same_money_in_another_unit(bool typed)
    {
        var card = Card with { ListPrice = 3m, Units = [Piece, Box, Thousand] };
        var line = typed ? QuoteLineModel.Of(card, "TRY", 20m) : new QuoteLineModel(Stored(list: 3m, percent: 66.67m, net: 1m));
        if (typed)
        {
            line.SetNetPrice(1m);
        }

        line.Know(card);
        line.SetUnit(Box);
        Assert.Equal((30m, 66.67m, 10m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
        line.SetUnit(Thousand);
        Assert.Equal((3000m, 66.67m, 1000m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
        line.SetUnit(Piece);
        Assert.Equal((3m, 66.67m, 1m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
    }

    /// <summary>The numbers alone do not say what was typed: 10 % of 3,3333 is 3,00 too.</summary>
    [Fact]
    public void What_was_typed_last_leads()
    {
        var line = QuoteLineModel.Of(Card with { ListPrice = 3.3333m }, "TRY", 20m);
        line.SetNetPrice(3m);
        line.SetUnit(Box);
        Assert.Equal((33.333m, 30m), (line.ListPrice, line.NetPrice));

        line.SetUnit(Piece);
        line.SetDiscount(12.5m);
        line.SetUnit(Box);
        Assert.Equal((12.5m, 29.1664m), (line.DiscountPercent, line.NetPrice));
    }

    [Fact]
    public void A_typed_price_comes_back_exactly_from_a_smaller_unit()
    {
        var three = new QuoteUnit(Guid.NewGuid(), "Üçlü", 3m);
        var line = QuoteLineModel.Of(Card with { ListPrice = null, Units = [three, Piece] }, "TRY", 20m);
        line.SetNetPrice(1m);
        line.SetUnit(Piece);
        Assert.Equal(0.3333m, line.NetPrice);
        line.SetUnit(three);
        Assert.Equal(1m, line.NetPrice);
    }

    [Fact]
    public void An_alternative_goes_through_a_unit_its_card_lacks()
    {
        var line = QuoteLineModel.Of(Card with { Units = [Piece, Box, Thousand] }, "TRY", 20m);
        var other = line.AddAlternative(Card with { Id = Guid.NewGuid(), Units = [Piece, Thousand], ListPrice = 2m });
        line.SetUnit(Box);
        Assert.NotNull(other.ErrorOf("productId"));
        line.SetUnit(Thousand);
        Assert.Equal((2000m, null), (other.ListPrice, other.ErrorOf("productId")));
    }

    [Fact]
    public void Prices_that_disagree_go_to_the_new_unit_too()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        line.SetNetPrice(120m);
        line.SetUnit(Box);
        Assert.Equal((1000m, 1200m), (line.ListPrice, line.NetPrice));
        Assert.NotNull(line.ErrorOf("netPrice"));
        line.SetNetPrice(950m);
        Assert.Equal((5m, null), (line.DiscountPercent, line.PriceProblem));
    }

    [Fact]
    public void A_price_nobody_can_work_out_is_said_until_one_is_typed()
    {
        var line = new QuoteLineModel(Stored(3m, 0m, 3m) with { Alternatives = [Stored(null, null, 40m) with { ProductId = Guid.NewGuid() }] });
        line.Know(Card);
        line.SetUnit(Box);
        var other = line.Alternatives[0];
        Assert.Equal(40m, other.NetPrice);
        Assert.StartsWith("Kart okunamadı", other.PriceWarning, StringComparison.Ordinal);
        line.SetUnit(Piece);
        Assert.Null(other.PriceWarning);
        line.SetUnit(Box);
        other.SetNetPrice(380m);
        Assert.Null(other.PriceWarning);

        var free = new QuoteLineModel("TRY", 20m);
        free.SetNetPrice(5m);
        free.SetUnit(Piece);
        Assert.Null(free.PriceWarning); // it was the price per the first unit
        free.SetUnit(Box);
        Assert.Equal((5m, "Fiyatı yeni birime göre kontrol edin."), (free.NetPrice, free.PriceWarning));
    }

    [Theory]
    [InlineData(null, 120.0)]
    [InlineData(10.0, 108.0)]
    public void The_discount_outlives_a_list_price_that_was_mistyped(double? percent, double net)
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        line.SetDiscount((decimal?)percent);
        line.SetListPrice(null);
        line.SetListPrice(120m);
        Assert.Equal(((decimal?)percent, (decimal)net), (line.DiscountPercent, line.NetPrice));

        line.SetListPrice(null);
        line.SetNetPrice(60m); // typed since: it stands
        line.SetListPrice(120m);
        Assert.Equal((50m, 60m), (line.DiscountPercent, line.NetPrice));
    }

    /// <summary>3,00 and 1,00 are 66,67 %, which would give 0,9999: the list price written again changes nothing that was typed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_same_list_price_typed_again_leaves_a_typed_net_price(bool typed)
    {
        var line = typed ? QuoteLineModel.Of(Card with { ListPrice = 3m }, "TRY", 20m) : new QuoteLineModel(Stored(list: 3m, percent: 66.67m, net: 1m));
        line.Know(Card);
        line.SetNetPrice(1m);
        line.SetListPrice(null);
        line.SetListPrice(3m);
        Assert.Equal((3m, 66.67m, 1m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
        line.SetUnit(Box); // it still leads
        Assert.Equal((30m, 66.67m, 10m), (line.ListPrice, line.DiscountPercent, line.NetPrice));

        line.SetListPrice(null);
        line.SetListPrice(40m); // another one keeps the percent
        Assert.Equal((66.67m, 13.332m), (line.DiscountPercent, line.NetPrice));
        line.SetNetPrice(13.333m);
        line.SetListPrice(null);
        line.SetNetPrice(null); // taken out by the user: it does not come back
        line.SetListPrice(40m);
        Assert.Equal((66.67m, 13.332m), (line.DiscountPercent, line.NetPrice));
    }

    /// <summary>A number that is no price is as little a new one as an emptied box: what led goes on leading.</summary>
    [Fact]
    public void A_list_price_that_is_no_price_loses_no_typed_net_price()
    {
        foreach (var wrong in new decimal?[] { 3.12345m, -1m, decimal.MaxValue, null })
        {
            var line = QuoteLineModel.Of(Card with { ListPrice = 3m }, "TRY", 20m);
            line.SetNetPrice(1m);
            line.SetListPrice(wrong);
            line.SetListPrice(3m);
            Assert.Equal((3m, 66.67m, 1m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
            line.SetUnit(Box);
            Assert.Equal(10m, line.NetPrice);

            var bare = new QuoteLineModel("TRY", 20m);
            bare.SetNetPrice(75m);
            bare.SetListPrice(wrong);
            bare.SetListPrice(null);
            bare.SetListPrice(wrong);
            bare.SetListPrice(100m);
            Assert.Equal((100m, 25m, 75m), (bare.ListPrice, bare.DiscountPercent, bare.NetPrice));
        }
    }

    [Fact]
    public void A_percent_or_a_net_price_nobody_can_use_loses_nothing_either()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        line.SetDiscount(10m);
        line.SetNetPrice(50.12345m);
        Assert.Equal((10m, 50.12345m, true), (line.DiscountPercent, line.NetPrice, line.ErrorOf("netPrice") is not null));
        line.SetNetPrice(null);
        line.SetListPrice(200m);
        Assert.Equal((10m, 180m), (line.DiscountPercent, line.NetPrice));

        var bare = new QuoteLineModel("TRY", 20m);
        bare.SetNetPrice(75m);
        bare.SetDiscount(10m); // refused: there is no list price
        Assert.NotNull(bare.ErrorOf("discountPercent"));
        bare.SetDiscount(null);
        bare.SetListPrice(100m);
        Assert.Equal((25m, 75m), (bare.DiscountPercent, bare.NetPrice));
    }

    /// <summary>A mistyped list price leaves the net price of before standing; that one was worked out, not typed, and does not lead.</summary>
    [Fact]
    public void A_net_price_nobody_typed_does_not_lead_after_a_wrong_list_price()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        line.SetListPrice(1.23456m);
        line.SetListPrice(300m);
        Assert.Equal((null, 300m), (line.DiscountPercent, line.NetPrice));
        line.SetDiscount(10m);
        line.SetListPrice(1.23456m);
        line.SetListPrice(null);
        line.SetListPrice(200m);
        Assert.Equal((10m, 180m), (line.DiscountPercent, line.NetPrice));
    }

    /// <summary>A percent nobody can use stops the net price from following, not from going along to the new unit.</summary>
    [Fact]
    public void A_net_price_goes_to_the_new_unit_while_the_percent_is_wrong()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m);
        line.SetDiscount(10m);
        line.SetDiscount(150m);
        line.SetUnit(Box);
        Assert.Equal((1000m, 150m, 900m), (line.ListPrice, line.DiscountPercent, line.NetPrice));
        line.SetUnit(Piece);
        Assert.Equal((100m, 90m), (line.ListPrice, line.NetPrice));
        line.SetUnit(Box);
        line.SetDiscount(20m);
        Assert.Equal(800m, line.NetPrice);
    }

    [Fact]
    public void A_card_under_a_line_without_a_unit_brings_its_price_with_the_first_one()
    {
        var line = new QuoteLineModel("TRY", 20m) { Description = "Serbest" };
        var other = line.AddAlternative(Card);
        Assert.Equal(("TRY", null), (other.Currency, other.ListPrice));
        line.SetUnit(Box);
        Assert.Equal(("USD", 1000m, 1000m), (other.Currency, other.ListPrice, other.NetPrice));
    }

    [Fact]
    public void The_card_a_line_is_ordered_as_goes_back_until_the_line_has_its_own()
    {
        var tied = Guid.NewGuid();
        var free = Stored(null, null, 5m) with { ProductId = null, OrderProductId = tied, OrderProductCode = "RLM-9" };
        var line = new QuoteLineModel(free with { Alternatives = [free, free] });
        line.Alternatives[1].Untie();
        var form = Form();
        form.Lines.Add(line);
        var sent = form.ToRequest(true).Lines![0];
        Assert.Equal((tied, tied, null), (sent.OrderProductId!.Value, sent.Alternatives![0].OrderProductId!.Value, sent.Alternatives[1].OrderProductId));

        line.Take(Card);
        sent = form.ToRequest(true).Lines![0];
        Assert.Equal((Card.Id, null), (sent.ProductId!.Value, sent.OrderProductId));
    }

    [Fact]
    public void What_was_said_about_the_quantity_of_a_card_goes_with_the_quantity()
    {
        var form = Form();
        var line = form.Add(Card);
        var other = line.AddAlternative(Card);
        form.Place(Refused(("lines[0].alternatives[0].productId", "Ana satırın miktarı bu karta uymuyor.")), []);
        Assert.NotNull(other.ErrorOf("productId"));
        line.Quantity = 2m;
        Assert.Null(other.ErrorOf("productId"));
    }

    [Fact]
    public void The_customer_of_the_draft_brings_its_person_back()
    {
        var (party, person) = (Guid.NewGuid(), Guid.NewGuid());
        var revision = new QuoteRevisionInfo(Guid.NewGuid(), 1, new(2027, 1, 1), new(2027, 1, 31), person, "Ali Veli", null, null, null, null, null, true, null, null, null, null, [], [1]);
        var form = new QuoteDraftModel(new(
            revision.QuoteId, "TK-1", party, "Çelik", QuoteStatus.Draft, false, null, true, null, null, null, null, null, default, null, revision, [], [], [1]), 20m);
        var before = form.Party;
        form.SetParty(null);
        Assert.Null(form.ContactName);
        form.SetParty(before);
        Assert.Equal((person, "Ali Veli", true), (form.ContactId!.Value, form.ContactName, form.ToRequest(true).ShowDiscount));
    }

    [Fact]
    public void Messages_go_to_their_box_stay_with_a_line_that_moves_and_leave_with_the_change()
    {
        var form = Form();
        var first = form.Add(Card);
        var second = form.Add("Serbest");
        var other = first.AddAlternative("Muadil");

        var rest = form.Place(Refused(
            ("lines[1].quantity", "Miktar yanlış."), ("lines[0].alternatives[0].netPrice", "Fiyat yanlış."), ("subject", "Konu uzun."), ("lines[0].code", "Kod yanlış."), ("lines", "Satır çok.")),
            ["subject"]);
        QuoteDraftModel.Move(form.Lines, second, -1);

        Assert.Equal(["Satır 1: Kod yanlış.", "Satır çok."], rest); // the code of a card has no box
        Assert.Equal(["Konu"], form.WrongHead);
        Assert.Equal("Satır 3 (alternatif)", QuoteLinePath.Read("lines[2].alternatives[0].code")!.Name);
        Assert.Equal(("Miktar yanlış.", "Fiyat yanlış.", "Konu uzun."), (form.Lines[0].ErrorOf("quantity"), other.ErrorOf("netPrice"), form.ErrorOf("subject")));
        Assert.Equal(["Satır 1", "Satır 2 (alternatif)"], form.WrongLines);

        second.Quantity = 5m;
        other.SetNetPrice(3m);
        Assert.Empty(form.WrongLines);
    }

    [Fact]
    public void What_is_missing_is_said_before_anything_is_sent_and_a_draft_may_lack_its_price()
    {
        var form = new QuoteDraftModel(new QuoteDefaults(30, 20m, null, null), new DateOnly(2027, 1, 1));
        var line = form.Add(string.Empty);
        line.VatRate = null;

        Assert.False(form.Check());
        Assert.NotNull(form.ErrorOf("partyId"));
        Assert.All(["description", "quantity", "unitId", "vatRate"], f => Assert.NotNull(line.ErrorOf(f)));
        Assert.Null(line.ErrorOf("netPrice"));
        Assert.Equal(1, form.Uncounted);
    }

    [Fact]
    public void The_last_valid_day_follows_the_date_until_it_is_chosen()
    {
        var form = Form();
        Assert.Equal(new DateTime(2027, 1, 31), form.ValidUntil);
        form.SetQuoteDate(new DateTime(2027, 2, 1));
        Assert.Equal(new DateTime(2027, 3, 3), form.ValidUntil);
        form.SetValidUntil(new DateTime(2027, 2, 10));
        form.SetQuoteDate(new DateTime(2027, 2, 5));
        Assert.Equal(new DateTime(2027, 2, 10), form.ValidUntil);
    }

    [Fact]
    public void Alternatives_are_in_no_total_and_currencies_stay_apart()
    {
        var form = Form();
        var dollars = form.Add(Card);
        dollars.Quantity = 2m;
        dollars.AddAlternative(Card).SetNetPrice(1m);
        var text = form.Add("Kargo");
        Assert.Equal("USD", text.Currency); // of the line above
        (text.Currency, text.Quantity) = ("TRY", 1m);
        text.SetNetPrice(50m);

        Assert.Equal([("TRY", 60m), ("USD", 240m)], form.Totals.Select(t => (t.Currency, t.Grand)).Order());
    }

    private static QuoteDraftModel Form() => new(new QuoteDefaults(30, 20m, null, null), new DateOnly(2027, 1, 1));

    private static ApiResult Refused(params (string Field, string Message)[] fields) => new()
    {
        Errors = [.. fields.Select(f => f.Message)],
        Fields = fields.ToDictionary(f => f.Field, f => (IReadOnlyList<string>)[f.Message]),
    };

    private static QuoteLineInfo Stored(decimal? list, decimal? percent, decimal? net) => new(
        Guid.NewGuid(), Card.Id, Card.Code, "6204", "SKF", 1.000m, Piece.Id, "Adet", list, percent, net, "TRY", 20m, null, null, false, []);
}
