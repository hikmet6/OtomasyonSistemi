using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Crm;

namespace Otomasyon.IntegrationTests;

/// <summary>How the discount of a customer fills itself in on a line, and when it keeps off (CRM-11).</summary>
public sealed class QuoteLineDiscountTests
{
    private static readonly QuoteUnit Piece = new(Guid.NewGuid(), "Adet", 1m);
    private static readonly QuoteUnit Box = new(Guid.NewGuid(), "Kutu", 10m);
    private static readonly QuoteCard Card = new(Guid.NewGuid(), "RLM-1", "6204 2RS", "SKF", true, [Piece, Box], 100m, "USD");
    private static readonly QuoteCardDiscount Skf = new(Card.Id, 5.00m, DiscountSource.Brand, "Marka: SKF");
    private static readonly QuoteCardDiscount General = new(Card.Id, 10m, DiscountSource.General, "Genel iskonto");

    [Fact]
    public void A_card_starts_with_the_discount_of_the_customer_and_another_unit_keeps_it()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        var other = line.AddAlternative(Card, General);
        Assert.Equal((100m, 5m, 95m, DiscountSource.Brand, "Marka: SKF"), Said(line));
        Assert.Equal((100m, 10m, 90m, DiscountSource.General, "Genel iskonto"), Said(other));

        line.SetUnit(Box);
        Assert.Equal((1000m, 5m, 950m, DiscountSource.Brand, "Marka: SKF"), Said(line));
        Assert.Equal((1000m, 10m, 900m, DiscountSource.General, "Genel iskonto"), Said(other));
        line.SetListPrice(2000m);
        Assert.Equal((2000m, 5m, 1900m, DiscountSource.Brand, "Marka: SKF"), Said(line));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_percent_or_a_net_price_typed_by_hand_is_not_touched(bool percent)
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        if (percent)
        {
            line.SetDiscount(20m);
        }
        else
        {
            line.SetNetPrice(80m);
        }

        Assert.Equal((100m, 20m, 80m, DiscountSource.Manual, null), Said(line));
        Assert.False(line.Apply(General));
        Assert.False(line.Apply(null));
        Assert.Equal((100m, 20m, 80m, DiscountSource.Manual, null), Said(line));
    }

    [Fact]
    public void An_emptied_percent_is_by_hand_too()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        line.SetDiscount(null);
        Assert.False(line.Apply(Skf));
        Assert.Equal((100m, null, 100m, DiscountSource.Manual, null), Said(line));
    }

    [Fact]
    public void Applying_replaces_the_rule_of_another_customer_and_takes_it_away_without_one()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        line.SetUnit(Box);
        Assert.True(line.Apply(General));
        Assert.False(line.Apply(General));
        Assert.Equal((1000m, 10m, 900m, DiscountSource.General, "Genel iskonto"), Said(line));

        line.SetUnit(Piece); // the list price is still the one of the card, per piece
        Assert.Equal((100m, 10m, 90m, DiscountSource.General, "Genel iskonto"), Said(line));
        Assert.True(line.Apply(null));
        Assert.Equal((100m, null, 100m, DiscountSource.None, null), Said(line));
        line.SetDiscount(3m);
        Assert.Equal(DiscountSource.Manual, line.DiscountSource);
    }

    /// <summary>Filling in is no typing: a list price that leads goes on leading, and the text typed for the price stays.</summary>
    [Fact]
    public void Applying_to_a_list_price_somebody_typed_keeps_that_price()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        line.SetListPrice(3.3333m);
        line.Apply(General);
        line.SetUnit(Box);
        Assert.Equal((33.333m, 10m, 29.9997m, DiscountSource.General, "Genel iskonto"), Said(line));
        line.SetUnit(Piece);
        Assert.Equal(3.3333m, line.ListPrice);
    }

    [Fact]
    public void Without_a_list_price_or_a_card_there_is_no_discount()
    {
        var none = QuoteLineModel.Of(Card with { ListPrice = null, Currency = null }, "TRY", 20m, Skf);
        Assert.Equal((null, null, null, DiscountSource.None, null), Said(none));
        Assert.False(none.Apply(Skf));
        var text = new QuoteLineModel("TRY", 20m) { Description = "Özel" };
        text.SetListPrice(100m);
        Assert.False(text.Apply(Skf));
        Assert.Equal((100m, null, 100m, DiscountSource.None, null), Said(text));
    }

    /// <summary>The card has no list price of its own: the one typed gets the discount by itself, as on any other card.</summary>
    [Fact]
    public void A_list_price_typed_on_a_card_without_one_gets_the_discount_of_the_customer()
    {
        var line = Priceless(Skf);
        Assert.True(line.DiscountWaits);
        line.SetListPrice(200m);
        Assert.Equal((200m, 5m, 190m, DiscountSource.Brand, "Marka: SKF"), Said(line));
        line.SetUnit(Box);
        Assert.Equal((2000m, 5m, 1900m, DiscountSource.Brand, "Marka: SKF"), Said(line));

        line = Priceless(null);
        line.SetListPrice(200m);
        Assert.Equal((200m, null, 200m, DiscountSource.None, null), Said(line));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void What_is_typed_by_hand_on_a_card_without_a_list_price_stands(bool percent, bool listFirst)
    {
        var line = Priceless(Skf);
        Action[] typing = [() => line.SetListPrice(200m), percent ? () => line.SetDiscount(20m) : () => line.SetNetPrice(160m)];
        foreach (var type in listFirst ? typing : typing.Reverse())
        {
            type();
        }

        Assert.Equal((200m, 20m, 160m, DiscountSource.Manual, null), Said(line));
    }

    /// <summary>Nothing of a discount that waits is sent: without a list price there is none.</summary>
    [Fact]
    public void A_discount_that_waits_is_not_saved()
    {
        var form = new QuoteDraftModel(new QuoteDefaults(15, 20m, null, null), new(2027, 1, 1));
        form.Lines.Add(Priceless(Skf));
        var sent = form.ToRequest(true).Lines![0];
        Assert.Equal((null, null, null, DiscountSource.None, null), (sent.ListPrice, sent.DiscountPercent, sent.NetPrice, sent.DiscountSource, sent.DiscountSourceText));
    }

    private static QuoteLineModel Priceless(QuoteCardDiscount? discount) => QuoteLineModel.Of(Card with { ListPrice = null, Currency = null }, "TRY", 20m, discount);

    /// <summary>A list price taken out and written again keeps the percent, so its source comes back with it.</summary>
    [Fact]
    public void The_source_goes_and_comes_with_the_list_price()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        line.SetListPrice(null);
        Assert.Equal((DiscountSource.None, null), (line.DiscountSource, line.DiscountSourceText));
        line.SetListPrice(200m);
        Assert.Equal((200m, 5m, 190m, DiscountSource.Brand, "Marka: SKF"), Said(line));
    }

    /// <summary>"uygula" while the list price is missing or wrong: the price that is typed then gets the customer of now, not the one before.</summary>
    [Fact]
    public void Applying_without_a_list_price_waits_for_it()
    {
        foreach (var wrong in new decimal?[] { null, 1.23456m })
        {
            var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
            line.SetListPrice(wrong);
            line.Apply(General);
            line.SetListPrice(200m);
            Assert.Equal((200m, 10m, 180m, DiscountSource.General, "Genel iskonto"), Said(line));

            line.SetListPrice(wrong);
            line.Apply(null);
            line.SetListPrice(100m);
            Assert.Equal((100m, null, 100m, DiscountSource.None, null), Said(line));
        }
    }

    /// <summary>The discount of the customer before was all that stood there; an emptied net price does not make it one by hand.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(95.12345)]
    public void Applying_replaces_the_rule_of_another_customer_also_when_the_net_price_was_emptied(double? net)
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        line.SetListPrice(null);
        line.SetNetPrice((decimal?)net);
        line.Apply(General);
        Assert.Equal((true, false), (line.DiscountWaits, line.IsByHand));
        line.SetNetPrice(null);
        line.SetListPrice(200m);
        Assert.Equal((200m, 10m, 180m, DiscountSource.General, "Genel iskonto"), Said(line));

        line.SetNetPrice(null); // beside a list price it is none either
        Assert.True(line.Apply(Skf));
        Assert.Equal((200m, 5m, 190m, DiscountSource.Brand, "Marka: SKF"), Said(line));
    }

    /// <summary>An emptied net price is no price by hand: what it covered comes with the next list price, the customer of now included.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(1.23456)]
    public void A_net_price_typed_without_a_list_price_and_emptied_gives_the_discount_back(double? wrong)
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        TypeAndEmpty(apply: false);
        line.SetListPrice(200m);
        Assert.Equal((200m, 5m, 190m, DiscountSource.Brand, "Marka: SKF"), Said(line));

        TypeAndEmpty(apply: true);
        Assert.Equal((wrong is null, false), (line.DiscountWaits, line.IsByHand));
        line.SetListPrice(100m);
        Assert.Equal((100m, 10m, 90m, DiscountSource.General, "Genel iskonto"), Said(line));

        line.SetDiscount(20m);
        TypeAndEmpty(apply: true);
        line.SetListPrice(200m);
        Assert.Equal((200m, 20m, 160m, DiscountSource.Manual, null), Said(line));

        line.SetListPrice((decimal?)wrong);
        line.SetDiscount(8m); // it waits for its list price
        line.SetNetPrice(75m);
        line.SetNetPrice(null);
        line.SetListPrice(100m);
        Assert.Equal((100m, 8m, 92m, DiscountSource.Manual, null), Said(line));

        void TypeAndEmpty(bool apply)
        {
            line.SetListPrice((decimal?)wrong);
            line.SetNetPrice(75m);
            line.SetNetPrice(80m);
            Assert.False(apply && line.Apply(General));
            line.SetNetPrice(null);
        }
    }

    /// <summary>What a net price covered belonged to the card before.</summary>
    [Fact]
    public void Another_card_under_a_net_price_does_not_inherit_the_discount()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        line.SetListPrice(null);
        line.SetNetPrice(75m);
        line.Take(Card with { Id = Guid.NewGuid(), ListPrice = null, Currency = null });
        line.SetNetPrice(null);
        line.SetListPrice(200m);
        Assert.Equal((200m, null, 200m, DiscountSource.None, null), Said(line));
    }

    /// <summary>The list price typed after another unit is the very one worked out: the net price stands, and its percent is that of the two as they are now.</summary>
    [Fact]
    public void The_same_list_price_after_another_unit_has_a_percent_that_fits()
    {
        var thousand = new QuoteUnit(Guid.NewGuid(), "Koli", 1000m);
        var line = QuoteLineModel.Of(Card with { Units = [thousand, Piece] }, "TRY", 20m);
        line.SetListPrice(554.07m);
        line.SetNetPrice(478.84m);
        Assert.Equal(13.58m, line.DiscountPercent);
        line.SetListPrice(null);
        line.SetUnit(Piece);
        line.SetListPrice(0.5541m);
        Assert.Equal((0.5541m, 13.59m, 0.4788m, DiscountSource.Manual, null), Said(line));
        Assert.Null(line.PriceProblem);
    }

    /// <summary>A percent typed while there is no list price is by hand, whatever the customer gets; one nobody can use is none.</summary>
    [Fact]
    public void Applying_leaves_a_percent_that_waits_for_its_list_price_and_replaces_a_wrong_one()
    {
        var line = QuoteLineModel.Of(Card, "TRY", 20m, Skf);
        line.SetListPrice(null);
        line.SetDiscount(8m);
        line.Apply(General);
        Assert.Equal((false, true), (line.DiscountWaits, line.IsByHand));
        line.SetDiscount(null); // taken back: then the customer of now counts, not the one before
        line.SetListPrice(100m);
        Assert.Equal((100m, 10m, 90m, DiscountSource.General, "Genel iskonto"), Said(line));

        line.SetDiscount(150m);
        Assert.Equal(DiscountSource.Manual, line.DiscountSource);
        Assert.True(line.Apply(Skf));
        Assert.Equal((100m, 5m, 95m, DiscountSource.Brand, "Marka: SKF"), Said(line));
    }

    /// <summary>A net price that was written without a list price is the user's: the discount leaves it alone.</summary>
    [Fact]
    public void Applying_does_not_wait_over_a_stored_net_price()
    {
        var line = new QuoteLineModel(new QuoteLineInfo(Guid.NewGuid(), Card.Id, Card.Code, "6204", "SKF", 1m, Piece.Id, "Adet", null, null, 75m, "TRY", 20m, null, null, false, []));
        Assert.False(line.Apply(General));
        line.SetListPrice(100m);
        Assert.Equal((100m, 25m, 75m, DiscountSource.Manual, null), Said(line));
    }

    /// <summary>An alternative under free text has no unit before its line has one: the price comes with it, and so does the discount.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_line_without_a_unit_gets_the_discount_with_its_first_one(bool typed)
    {
        var line = new QuoteLineModel("TRY", 20m) { Description = "Takım" };
        var other = line.AddAlternative(Card, Skf);
        if (typed)
        {
            other.SetDiscount(8m);
        }

        line.SetUnit(Box);
        Assert.Equal(typed ? (1000m, 8m, 920m, DiscountSource.Manual, null) : (1000m, 5m, 950m, DiscountSource.Brand, "Marka: SKF"), Said(other));
    }

    /// <summary>A list price typed before the line has its first unit gets the discount at once, as on any other card, and keeps it in every unit.</summary>
    [Fact]
    public void A_list_price_typed_before_the_first_unit_gets_the_discount_of_the_customer()
    {
        var (line, other) = Alternative();
        other.SetListPrice(200m);
        Assert.Equal((200m, 5m, 190m, DiscountSource.Brand, "Marka: SKF"), Said(other));
        line.SetUnit(Box); // a price typed before there was a unit is a price per the first one
        line.SetUnit(Piece);
        Assert.Equal((20m, 5m, 19m, DiscountSource.Brand, "Marka: SKF"), Said(other));

        // A net price that was typed and taken back was none.
        (_, other) = Alternative();
        other.SetNetPrice(75m);
        other.SetNetPrice(null);
        other.SetListPrice(200m);
        Assert.Equal((200m, 5m, 190m, DiscountSource.Brand, "Marka: SKF"), Said(other));
    }

    /// <summary>What is written by hand stands in every order of typing, before the first unit and after it.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void What_is_typed_by_hand_before_the_first_unit_stands(bool percent, bool listFirst)
    {
        var (line, other) = Alternative();
        Action[] typing = [() => other.SetListPrice(200m), percent ? () => other.SetDiscount(20m) : () => other.SetNetPrice(160m)];
        foreach (var type in listFirst ? typing : typing.Reverse())
        {
            type();
        }

        Assert.Equal((200m, 20m, 160m, DiscountSource.Manual, null), Said(other));
        line.SetUnit(Box);
        Assert.Equal((200m, 20m, 160m, DiscountSource.Manual, null), Said(other));
    }

    private static (QuoteLineModel Line, QuoteOfferModel Other) Alternative()
    {
        var line = new QuoteLineModel("TRY", 20m) { Description = "Takım" };
        return (line, line.AddAlternative(Card, Skf));
    }

    [Fact]
    public void A_stored_line_goes_back_with_its_source_and_an_old_one_counts_as_typed()
    {
        var stored = new QuoteLineInfo(Guid.NewGuid(), Card.Id, Card.Code, "6204", "SKF", 1m, Piece.Id, "Adet", 100m, 5m, 95m, "TRY", 20m, null, null, false, []);
        var ruled = new QuoteLineModel(stored with { DiscountSource = DiscountSource.Brand, DiscountSourceText = "Marka: SKF" });
        var old = new QuoteLineModel(stored);
        var bare = new QuoteLineModel(stored with { DiscountPercent = 0m, NetPrice = 100m });
        var nearly = new QuoteLineModel(stored with { ListPrice = 1000m, DiscountPercent = 0m, NetPrice = 999.99m }); // too little for a percent, and still typed

        Assert.True(ruled.Apply(General));
        Assert.False(old.Apply(General));
        Assert.True(bare.Apply(General));
        Assert.False(nearly.Apply(General));
        Assert.Equal(999.99m, nearly.NetPrice);
        Assert.Equal((95m, DiscountSource.Manual), (old.NetPrice, old.DiscountSource));
    }

    [Fact]
    public void The_form_sends_the_source_of_every_offer()
    {
        var form = new QuoteDraftModel(new QuoteDefaults(15, 20m, null, null), new(2027, 1, 1));
        var line = form.Add(Card, Skf);
        line.AddAlternative(Card, General).SetNetPrice(50m);
        line.AddAlternative("Muadil");

        var sent = form.ToRequest(true).Lines![0];
        Assert.Equal((DiscountSource.Brand, "Marka: SKF"), (sent.DiscountSource, sent.DiscountSourceText));
        Assert.Equal([(DiscountSource.Manual, null), (DiscountSource.None, null)], sent.Alternatives!.Select(a => (a.DiscountSource, a.DiscountSourceText)));
    }

    private static (decimal?, decimal?, decimal?, DiscountSource, string?) Said(QuoteOfferModel offer) =>
        (offer.ListPrice, offer.DiscountPercent, offer.NetPrice, offer.DiscountSource, offer.DiscountSourceText);
}
