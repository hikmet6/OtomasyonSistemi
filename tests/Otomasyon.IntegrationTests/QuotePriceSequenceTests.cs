using System.Globalization;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Crm;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The price of a quote line under many random sequences of what a user can do (CRM-04, CRM-11): each review of it had found one more
/// sequence with a silently wrong price. The seed is fixed, so a failure comes back, and its message is the sequence.
/// </summary>
public sealed class QuotePriceSequenceTests
{
    private const int SequencesPerStart = 1000;
    private const int Steps = 12;

    private static readonly QuoteUnit[] Units = [new(Guid.NewGuid(), "Adet", 1m), new(Guid.NewGuid(), "Üçlü", 3m), new(Guid.NewGuid(), "Koli", 1000m)];
    private static readonly QuoteCard Card = new(Guid.NewGuid(), "RLM-1", "6204 2RS", "SKF", true, Units, 3m, "USD");

    private static readonly decimal?[] Lists = [null, 3.12345m, -1m, 3m, 3.3333m, 40m, 100m, 0m];
    private static readonly decimal?[] Percents = [null, 150m, 12.345m, 0m, 10m, 66.67m];
    private static readonly decimal?[] Nets = [null, 50.12345m, -1m, 1m, 2.5m, 75m, 120m];
    private static readonly decimal?[] NoLists = [null, 3.12345m, -1m];

    [Theory]
    [InlineData("card")]
    [InlineData("card without a price")]
    [InlineData("free text")]
    [InlineData("alternative")]
    [InlineData("first unit")]
    [InlineData("stored net")]
    [InlineData("stored percent")]
    [InlineData("stored rule")]
    [InlineData("stored alone")]
    [InlineData("stored draft")]
    public void No_sequence_ends_in_a_price_nobody_meant(string start)
    {
        var random = new Random(20270101 + start.Sum(c => c));
        for (var i = 0; i < SequencesPerStart; i++)
        {
            var run = new Run(start);
            for (var step = 0; step < Steps; step++)
            {
                run.Step(random);
            }
        }
    }

    [Theory]
    [InlineData("stored net")]
    [InlineData("stored percent")]
    [InlineData("stored rule")]
    [InlineData("stored alone")]
    [InlineData("stored draft")]
    public void Opening_and_saving_changes_no_number(string start)
    {
        var stored = StoredLine(start)!;
        var line = new QuoteLineModel(stored);
        line.Know(Card);
        var form = new QuoteDraftModel(new QuoteDefaults(30, 20m, null, null), new DateOnly(2027, 1, 1));
        form.Lines.Add(line);
        var sent = form.ToRequest(true).Lines![0];
        Assert.Equal((stored.ListPrice, stored.DiscountPercent, stored.NetPrice, stored.Currency), (sent.ListPrice, sent.DiscountPercent, sent.NetPrice, sent.Currency));
        Assert.Equal(stored.DiscountSourceText, sent.DiscountSourceText);
    }

    private static QuoteLineInfo? StoredLine(string start) => start switch
    {
        "stored net" => Stored(3m, 66.67m, 1m),
        "stored percent" => Stored(100m, 10m, 90m),
        "stored rule" => Stored(100m, 7.31m, 92.69m) with { DiscountSource = DiscountSource.General, DiscountSourceText = Rule(7.31m).SourceText },
        "stored alone" => Stored(null, null, 75m),
        "stored draft" => Stored(100m, 10m, null),
        _ => null,
    };

    private static QuoteLineInfo Stored(decimal? list, decimal? percent, decimal? net) => new(
        Guid.NewGuid(), Card.Id, Card.Code, "6204", "SKF", 1m, Units[0].Id, "Adet", list, percent, net, "TRY", 20m, null, null, false, []);

    /// <summary>What a customer gets: a percent that no user types here and no other customer has.</summary>
    private static QuoteCardDiscount Rule(decimal percent) =>
        new(Card.Id, percent, DiscountSource.General, string.Create(CultureInfo.InvariantCulture, $"Kural {percent}"));

    private static bool IsPrice(decimal? price) => price is not null && QuoteMath.CheckPrice(price, null, null) is null;

    /// <summary>One line that is edited, a twin that takes a detour before every step, and what the user would say stands there.</summary>
    private sealed class Run
    {
        private readonly List<string> trace = [];
        private readonly (QuoteLineModel Line, QuoteOfferModel Offer) main;
        private readonly (QuoteLineModel Line, QuoteOfferModel Offer) twin;
        private readonly HashSet<decimal> rulesBefore = [];
        private decimal nextRule = 8m;
        private decimal? rule;

        /// <summary>Nobody replaced the discount of the customer, or its lack, by hand; a net price typed without a list price only covers it.</summary>
        private bool ruleStands;

        /// <summary>The net price that was typed last, until the user replaces it, with its unit; null when that is not certain.</summary>
        private (decimal Price, Guid? Unit)? net;

        /// <summary>The percent that was typed last beside a list price, until the user replaces it.</summary>
        private decimal? percent;

        /// <summary>The percent by hand that a net price typed without a list price covers: it comes back when that one is emptied.</summary>
        private decimal? covered;

        /// <summary>A percent typed without a list price comes with the next one; below it, whether the line was by hand before.</summary>
        private decimal? percentToCome;
        private bool byHandBelow;

        /// <summary>The last list price that was one; null when a net price was typed without it.</summary>
        private (decimal Price, Guid? Unit)? list;

        /// <summary>The price of the card comes with the first unit; its discount comes with the first price, whichever that is.</summary>
        private bool awaits;

        public Run(string start)
        {
            (main, twin) = (Begin(start), Begin(start));
            trace.Add(start);
            awaits = start == "first unit";
            rule = start is "card" or "card without a price" or "alternative" or "first unit" or "stored rule" ? 7.31m : null;
            net = start switch { "stored net" => (1m, Units[0].Id), "stored alone" => (75m, Units[0].Id), _ => null };
            percent = start is "stored percent" or "stored draft" ? 10m : null;
            ruleStands = start is not ("stored net" or "stored percent" or "stored draft");
            list = Offer.ListPrice is { } price ? (price, Offer.UnitId) : null;
        }

        private QuoteOfferModel Offer => main.Offer;

        private bool NetStandsAlone => net is not null && list is null;

        public void Step(Random random)
        {
            Detour(random);
            switch (random.Next(12))
            {
                case 0 or 1:
                    TypeList(PickPrice(random, Lists));
                    break;
                case 2 or 3:
                    TypePercent(Pick(random, Percents));
                    break;
                case 4 or 5:
                    TypeNet(PickPrice(random, Nets));
                    break;
                case 6 or 7:
                    ChooseUnit(Pick(random, Units));
                    break;
                case 8:
                    var (currency, before) = (Pick(random, QuoteMath.Currencies), Prices(Offer));
                    Both(currency, t => t.Offer.Currency = currency);
                    That(before == Prices(Offer), "another currency converts nothing");
                    break;
                case 9:
                    // The box is emptied, and after another unit the very price that was meant is typed again.
                    TypeList(null);
                    Check();
                    ChooseUnit(Pick(random, Units));
                    Check();
                    TypeList(list is { } meant ? Now(meant) : Pick(random, Lists));
                    break;
                case 10:
                    // A net price is typed without a list price and taken back.
                    TypeList(Pick(random, NoLists));
                    Check();
                    TypeNet(PickPrice(random, Nets));
                    Check();
                    TypeNet(null);
                    Check();
                    TypeList(PickPrice(random, Lists));
                    break;
                default:
                    Apply(random.Next(4) == 0 ? null : nextRule += 0.01m);
                    break;
            }

            Check();
        }

        private static T Pick<T>(Random random, IReadOnlyList<T> values) => values[random.Next(values.Count)];

        /// <summary>One of <paramref name="values"/>, or any price up to 1000: only crooked numbers show what rounding does in another unit.</summary>
        private static decimal? PickPrice(Random random, IReadOnlyList<decimal?> values) => random.Next(3) == 0 ? random.Next(1, 100_000) / 100m : Pick(random, values);

        private static (QuoteLineModel, QuoteOfferModel) Begin(string start)
        {
            if (StoredLine(start) is { } stored)
            {
                var opened = new QuoteLineModel(stored);
                opened.Know(Card);
                return (opened, opened);
            }

            if (start is "card" or "card without a price")
            {
                var line = QuoteLineModel.Of(start == "card" ? Card : Card with { ListPrice = null, Currency = null }, "TRY", 20m, Rule(7.31m));
                return (line, line);
            }

            var text = new QuoteLineModel("TRY", 20m, start == "first unit" ? null : Units[0]);
            text.Know(Card); // free text has no units of its own to compare
            return (text, start == "free text" ? text : text.AddAlternative(Card, Rule(7.31m)));
        }

        /// <summary>The twin goes to another unit and back, or mistypes its list price and mends it: as if it never had.</summary>
        private void Detour(Random random)
        {
            if (random.Next(2) == 0 && twin.Line.UnitId is { } unit)
            {
                twin.Line.SetUnit(Pick(random, Units));
                twin.Line.SetUnit(Units.Single(u => u.Id == unit));
            }
            else if (twin.Offer is { NetPrice: not null, ListPrice: { } price } && IsPrice(price))
            {
                twin.Offer.SetListPrice(Pick(random, NoLists));
                twin.Offer.SetListPrice(Pick(random, NoLists));
                twin.Offer.SetListPrice(price);
            }
        }

        private void TypeList(decimal? typed)
        {
            var (before, others) = (Offer.ListPrice, (Offer.NetPrice, Offer.IsByHand));
            Both($"liste {typed}", t => t.Offer.SetListPrice(typed));
            That(Offer.ListPrice == typed, "the box says what was typed");
            if (typed is not null)
            {
                StopsWaiting();
            }

            if (!IsPrice(typed))
            {
                That(others == (Offer.NetPrice, Offer.IsByHand), "a list price that is none changes nothing else");
                return;
            }

            if (typed == before)
            {
                return;
            }

            ruleStands &= !NetStandsAlone;
            // A net price typed without a list price, or above it, waited for this one. Otherwise another list price is a new net price.
            if (net is { } led && list is { } last && typed != Now(last) && Now(led) <= Now(last))
            {
                net = null;
            }

            // The very price that is meant is no other one: it is still worked out from the unit it was given in.
            list = list is { } same && Now(same) == typed ? list : (typed!.Value, Offer.UnitId);
            TakePercentToCome();
        }

        private void TypePercent(decimal? typed)
        {
            var (before, hasList, byHand, others) = (Offer.DiscountPercent, IsPrice(Offer.ListPrice), Offer.IsByHand, (Offer.ListPrice, Offer.NetPrice));
            Both($"yüzde {typed}", t => t.Offer.SetDiscount(typed));
            That(Offer.DiscountPercent == typed, "the box says what was typed");
            if (typed == before)
            {
                return;
            }

            if (typed is { } wrong && !(hasList && QuoteMath.IsPercent(wrong)))
            {
                That(others == (Offer.ListPrice, Offer.NetPrice), "a percent nobody can use changes nothing else");
                byHandBelow = percentToCome is null ? byHand : byHandBelow;
                percentToCome = QuoteMath.IsPercent(wrong) ? wrong : null;
                return;
            }

            percentToCome = null;
            That(typed is null || Offer.DiscountSource == DiscountSource.Manual, "a typed percent is by hand");
            // Without a discount below it, a percent that is taken out again leaves the net price that led.
            if (Offer.ListPrice is not null && !(typed is null && net is { } led && (list is not { } last || Now(led) > Now(last))))
            {
                PercentLeads(typed);
                ruleStands &= !Offer.IsByHand;
            }
        }

        private void TypeNet(decimal? typed)
        {
            var (before, hasList, others) = (Offer.NetPrice, IsPrice(Offer.ListPrice), (Offer.ListPrice, Offer.DiscountPercent));
            Both($"net {typed}", t => t.Offer.SetNetPrice(typed));
            That(Offer.NetPrice == typed, "the box says what was typed");
            if (typed == before)
            {
                return;
            }

            That(others.ListPrice == Offer.ListPrice, "a net price changes no list price");
            if (typed is not { } price)
            {
                // Beside a wrong list price the percent it covered is seen again at once.
                That(others.DiscountPercent == Offer.DiscountPercent || (NetStandsAlone && others.DiscountPercent is null), "an emptied net price changes nothing else");
                byHandBelow = NetStandsAlone ? !ruleStands : byHandBelow;
                percent = NetStandsAlone ? covered : percent;
                net = null;
            }
            else if (!IsPrice(price))
            {
                That(others == (Offer.ListPrice, Offer.DiscountPercent), "a net price that is none changes nothing else");
            }
            else
            {
                That(Offer.IsByHand && Offer.DiscountSource is DiscountSource.Manual or DiscountSource.None, "a typed net price is by hand");
                StopsWaiting();
                ruleStands &= !hasList && percentToCome is null;
                covered = hasList ? null : percentToCome ?? (NetStandsAlone ? covered : percent);
                (net, percent, percentToCome) = ((price, Offer.UnitId), null, null);
                list = hasList ? list : null;
            }
        }

        private void ChooseUnit(QuoteUnit unit)
        {
            Both($"birim {unit.Name}", t => t.Line.SetUnit(unit));
            net = net is { Unit: null } typed ? (typed.Price, unit.Id) : net;
            list = list is { Unit: null } other ? (other.Price, unit.Id) : list;
            if (awaits)
            {
                (awaits, list) = (false, (Card.PriceFor(unit.Id)!.Value, unit.Id));
                TakePercentToCome();
            }
        }

        private void Apply(decimal? given)
        {
            var (byHand, before) = (percentToCome is null ? Offer.IsByHand : byHandBelow, Prices(Offer));
            Both($"uygula {given}", t => t.Offer.Apply(given is { } some ? Rule(some) : null));
            if (Offer.ProductId is null || byHand)
            {
                That(before == Prices(Offer), "what was written by hand stays");
                if (Offer.ProductId is not null && NetStandsAlone && ruleStands)
                {
                    Replace();
                }

                return;
            }

            Replace();
            (percent, ruleStands) = (null, true);
            if (IsPrice(Offer.ListPrice))
            {
                That((Offer.DiscountPercent, Offer.DiscountSourceText) == (given, given is { } now ? Rule(now).SourceText : null), "the discount of the customer now stands there");
            }

            void Replace()
            {
                if (rule is { } gone)
                {
                    rulesBefore.Add(gone);
                }

                rule = given;
            }
        }

        /// <summary>A price was typed before the first unit: that of the card does not come any more; the discount stays.</summary>
        private void StopsWaiting() => awaits = false;

        private void TakePercentToCome()
        {
            if (percentToCome is { } waited)
            {
                (percentToCome, ruleStands) = (null, false);
                PercentLeads(waited);
            }
        }

        /// <summary>The very percent of a net price that leads contradicts nothing: that price stands to the last digit.</summary>
        private void PercentLeads(decimal? typed)
        {
            var agrees = net is { } led && typed is not null && Offer.ListPrice is { } beside && Now(led) <= beside && typed == QuoteMath.Discount(beside, Now(led));
            (net, percent) = (agrees ? net : null, agrees ? null : typed);
        }

        private void Check()
        {
            That(Prices(Offer) == Prices(twin.Offer) && Offer.DiscountSource == twin.Offer.DiscountSource, $"the detour of the twin left {Prices(twin.Offer)}");
            if (net is { } led && (Offer.NetPrice is null || IsPrice(Offer.NetPrice)))
            {
                That(Offer.NetPrice == Now(led), $"the net price typed last is {Now(led)}");
            }

            if (Offer is { ListPrice: { } shown, NetPrice: { } price, PriceProblem: null })
            {
                var said = Offer.DiscountPercent ?? 0m;
                That(price == QuoteMath.Net(shown, said) || (Offer.IsByHand && percent is null && said == QuoteMath.Discount(shown, price)), "the prices agree");
                That(percent is not { } typed || typed == said, "the percent typed last stands");
                That(Offer.DiscountSourceText is not { } text || (said == rule && text == Rule(said).SourceText), "a rule gives its own percent");
            }

            if (Offer is { ListPrice: { } beside, NetPrice: { } shownNet } && IsPrice(beside) && IsPrice(shownNet) && shownNet <= beside && QuoteMath.IsPercent(Offer.DiscountPercent ?? 0m))
            {
                That(Offer.PriceProblem is null, "three right numbers can be saved");
            }

            if (ruleStands && net is null && Offer is { ListPrice: not null, PriceProblem: null })
            {
                That((Offer.DiscountPercent, Offer.DiscountSourceText) == (rule, rule is { } gets ? Rule(gets).SourceText : null), "the discount of the customer stands until somebody replaces it");
            }

            That(Offer.DiscountPercent is not { } old || !rulesBefore.Contains(old), "no percent of a customer before");
            That(Offer.PriceWarning is null, "the card knows its units");
        }

        private decimal Now((decimal Price, Guid? Unit) price) =>
            price.Unit == Offer.UnitId ? price.Price : QuoteMath.PerUnit(price.Price, Card.FactorOf(price.Unit)!.Value, Card.FactorOf(Offer.UnitId)!.Value);

        private void Both(string what, Action<(QuoteLineModel Line, QuoteOfferModel Offer)> act)
        {
            trace.Add(what);
            act(main);
            act(twin);
        }

        private void That(bool holds, string expected)
        {
            if (!holds)
            {
                Assert.Fail($"{expected}\n{string.Join(" > ", trace)}\n{Prices(Offer)} {Offer.DiscountSource} {Offer.DiscountSourceText}");
            }
        }

        private static (decimal? List, decimal? Percent, decimal? Net) Prices(QuoteOfferModel offer) => (offer.ListPrice, offer.DiscountPercent, offer.NetPrice);
    }
}
