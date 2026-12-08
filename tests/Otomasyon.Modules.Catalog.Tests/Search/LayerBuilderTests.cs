using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Search;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Search;

/// <summary>
/// The layers of a reading, their order and pages, over an index in memory with the shipped dictionary (issue 08); the
/// stock tier with a stock answer the test sets.
/// </summary>
public sealed class LayerBuilderTests
{
    private readonly SearchWorld world = new();

    [Fact]
    public async Task A_full_code_fills_the_layers_one_to_four()
    {
        world.Card("6204-2RSH", SabitBilyali, SKF);
        world.Card("6204 2RS", SabitBilyali, FAG);
        world.Card("6204LLU", SabitBilyali, NTN);
        world.Card("6204 2RSL", SabitBilyali, Koyo);
        world.Card("6204 2RS C3", SabitBilyali, NSK);
        world.Card("6204ZZ", SabitBilyali, NSK);
        world.Card("6204", SabitBilyali, ORS);
        world.Card("6205 2RS", SabitBilyali, SKF);

        var answer = await world.SearchAsync("6204 2RS");

        Assert.Equal(SearchKind.Designation, answer.Kind);
        var group = answer.Only();
        Assert.Equal(("6204|MUHUR-2", null), (group.Reading!.Key, group.Reading.Label));
        Assert.Equal(["6204 2RS", "6204-2RSH", "6204LLU"], group.Codes(SearchLayer.Exact));
        Assert.Equal(["6204 2RSL"], group.Codes(SearchLayer.Conditional));
        Assert.Contains("MUHUR-2", group.Layer(SearchLayer.Conditional).Cards[0].Reason, StringComparison.Ordinal);
        Assert.Equal(["6204 2RS C3"], group.Codes(SearchLayer.SameBaseWithQuery));
        Assert.Equal(["6204", "6204ZZ"], group.Codes(SearchLayer.SameBaseOther));
        Assert.Empty(group.Codes(SearchLayer.SameSize));
        Assert.Contains(SearchEngine.NoSizes, answer.Notices);
        Assert.True(group.Layer(SearchLayer.Exact).Cards.Single(c => c.Designation == "6204 2RS").SameCode);
        Assert.DoesNotContain(answer.Groups.SelectMany(g => g.Layers).SelectMany(l => l.Cards), c => c.Designation == "6205 2RS");
    }

    [Fact]
    public async Task A_bare_base_code_puts_every_card_with_an_affix_in_layer_three()
    {
        world.Card("6204-2RSH", SabitBilyali, SKF);
        world.Card("6204", SabitBilyali, ORS);
        world.Card("6204 ZZ C3", SabitBilyali, FAG);

        var group = (await world.SearchAsync("6204")).Only();

        Assert.Equal(["6204"], group.Codes(SearchLayer.Exact));
        Assert.Equal(["6204-2RSH", "6204 ZZ C3"], group.Codes(SearchLayer.SameBaseWithQuery));
    }

    [Fact]
    public async Task Layer_five_holds_other_base_codes_of_the_same_size_with_the_written_classes_first()
    {
        var angular = world.Base("7206", EgikBilyali, 30, 62, 16);
        var deep = world.Base("6206", SabitBilyali, 30, 62, 16);
        var narrow = world.Base("16006", SabitBilyali, 30, 62, 9);
        world.Card("7206 BE", EgikBilyali, SKF, baseCodeId: angular.Id);
        world.Card("6206 2RS", SabitBilyali, FAG, baseCodeId: deep.Id);
        world.Card("16006", SabitBilyali, FAG, baseCodeId: narrow.Id);

        var group = (await world.SearchAsync("7206 B")).Only();

        Assert.Equal("7206|B40", group.Reading!.Key);
        Assert.Equal(["7206 BE"], group.Codes(SearchLayer.Exact));
        Assert.Equal(["6206 2RS"], group.Codes(SearchLayer.SameSize));
        Assert.Equal("6206", group.Layer(SearchLayer.SameSize).Cards[0].BaseCode);
    }

    [Fact]
    public async Task A_Belirsiz_card_of_the_base_code_is_in_layer_four_with_its_badge()
    {
        world.Card("22210 E", OynakMakarali, SKF);
        var nsk = world.Card("22210EAXY9", OynakMakarali, NSK);

        var group = (await world.SearchAsync("22210 E")).Only();

        Assert.Equal(ParseStatus.Ambiguous, nsk.ParseStatus);
        Assert.Equal(["22210 E"], group.Codes(SearchLayer.Exact));
        var other = Assert.Single(group.Layer(SearchLayer.SameBaseOther).Cards);
        Assert.Equal(("22210EAXY9", ParseStatus.Ambiguous), (other.Designation, other.ParseStatus));
        Assert.StartsWith("Belirsiz", other.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_code_read_two_ways_gives_labelled_groups_and_the_card_shows_as_tentative_after_the_keyed_ones()
    {
        world.Card("6082-RS", SabitBilyali, SKF);
        var ors = world.Card("6082RS", SabitBilyali, ORS);
        world.Stock(ors, SearchWorld.Depo1, 5);

        var answer = await world.SearchAsync("6082RS", SearchWorld.Depo1);

        Assert.Equal(["6082 · RS", "608 · 2RS"], answer.Groups.Select(g => g.Reading?.Label));
        var exact = answer.Groups[0].Layer(SearchLayer.Exact).Cards;
        Assert.Equal(["6082-RS", "6082RS"], exact.Select(c => c.Designation));
        Assert.Equal([false, true], exact.Select(c => c.Tentative));
        var tentative = Assert.Single(answer.Groups[1].Layer(SearchLayer.Exact).Cards);
        Assert.Equal((ors.Id, true), (tentative.Id, tentative.Tentative));
        Assert.StartsWith("Olası", tentative.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_identifier_resolves_its_card_and_lists_the_card_layers_without_it()
    {
        var card = world.Card("6204-2RSH", SabitBilyali, SKF);
        world.Card("6204 2RS", SabitBilyali, FAG);

        var answer = await world.SearchAsync(card.InternalCode.ToLowerInvariant().Replace("-", string.Empty, StringComparison.Ordinal));

        Assert.Equal(SearchKind.Identifier, answer.Kind);
        Assert.Equal(SearchMatch.InternalCode, answer.Resolved!.By);
        Assert.Equal(card.Id, Assert.Single(answer.Resolved.Cards).Id);
        var group = answer.Only();
        Assert.Equal(["6204 2RS"], group.Codes(SearchLayer.Exact));
    }

    [Fact]
    public async Task Card_exceptions_and_the_group_of_an_identified_card_reach_layers_one_and_two()
    {
        var card = world.Card("6204-2RSH", SabitBilyali, SKF);
        var notEquivalent = world.Card("6204 2RS", SabitBilyali, FAG);
        var equivalent = world.Card("6305 2RS", SabitBilyali, NSK);
        var conditional = world.Card("6305 ZZ", SabitBilyali, NTN);
        var member = world.Card("ABC 12", Gres, Koyo);
        world.Override(card, notEquivalent, EquivalenceOverrideKind.NotEquivalent);
        world.Override(card, equivalent, EquivalenceOverrideKind.Equivalent);
        world.Override(card, conditional, EquivalenceOverrideKind.Conditional);
        world.Group("Mühürlü 6204", card, member);

        var group = (await world.SearchAsync(card.InternalCode)).Only();

        var exact = group.Layer(SearchLayer.Exact).Cards;
        Assert.Equal(["6305 2RS", "ABC 12"], exact.Select(c => c.Designation));
        Assert.Equal(["Kart istisnası", "Grup: Mühürlü 6204"], exact.Select(c => c.Reason));
        Assert.Equal(["6305 ZZ"], group.Codes(SearchLayer.Conditional));
        Assert.Equal(["6204 2RS"], group.Codes(SearchLayer.SameBaseOther));
    }

    [Fact]
    public async Task A_passive_card_comes_after_the_active_ones_of_its_layer()
    {
        world.Card("6204 2RS", SabitBilyali, FAG, active: false);
        world.Card("6204-2RSH", SabitBilyali, SKF);

        var exact = (await world.SearchAsync("6204 2RS")).Only().Layer(SearchLayer.Exact).Cards;

        Assert.Equal([("6204-2RSH", true), ("6204 2RS", false)], exact.Select(c => (c.Designation, c.IsActive)));
    }

    [Fact]
    public async Task Stock_at_the_chosen_location_comes_first_then_stock_elsewhere_then_none()
    {
        var none = world.Card("6204 2RS", SabitBilyali, FAG);
        var elsewhere = world.Card("6204-2RSH", SabitBilyali, SKF);
        var here = world.Card("6204LLU", SabitBilyali, NTN);
        world.Stock(here, SearchWorld.Depo1, 2);
        world.Stock(elsewhere, SearchWorld.Magaza, 7);
        world.Stock(none, SearchWorld.Depo1, 0);

        var atDepo = await world.SearchAsync("6204 2RS", SearchWorld.Depo1);
        var nowhere = await world.SearchAsync("6204 2RS");
        var hidden = await world.SearchAsync("6204 2RS", SearchWorld.Depo1, stockVisible: false);

        Assert.Equal(["6204LLU", "6204-2RSH", "6204 2RS"], atDepo.Only().Codes(SearchLayer.Exact));
        Assert.Equal(["6204-2RSH", "6204LLU", "6204 2RS"], nowhere.Only().Codes(SearchLayer.Exact));
        Assert.Equal(["6204 2RS", "6204-2RSH", "6204LLU"], hidden.Only().Codes(SearchLayer.Exact));
        Assert.False(hidden.StockVisible);
        Assert.All(hidden.Only().Layer(SearchLayer.Exact).Cards, c => Assert.Null(c.Stock));
        Assert.Equal(2, world.StockCalls);
        Assert.Equal(2m, atDepo.Only().Layer(SearchLayer.Exact).Cards[0].Stock!.Branches.Single().Available);
    }

    [Fact]
    public async Task The_written_brand_comes_first_but_after_the_stock_tier()
    {
        var skf = world.Card("6204-2RSH", SabitBilyali, SKF);
        world.Card("6204DDU", SabitBilyali, NSK);
        world.Card("6204 2RS", SabitBilyali, FAG);

        var preferred = await world.SearchAsync("NSK 6204 2RS");
        world.Stock(skf, SearchWorld.Depo1, 1);
        var stocked = await world.SearchAsync("NSK 6204 2RS", SearchWorld.Depo1);

        Assert.Equal(["6204DDU", "6204 2RS", "6204-2RSH"], preferred.Only().Codes(SearchLayer.Exact));
        Assert.Equal(["6204-2RSH", "6204DDU", "6204 2RS"], stocked.Only().Codes(SearchLayer.Exact));
    }

    [Fact]
    public async Task Prices_only_for_a_caller_who_may_see_them()
    {
        world.Card("6204 2RS", SabitBilyali, FAG);

        var with = await world.SearchAsync(new SearchRequest("6204 2RS"), priceVisible: true);
        var without = await world.SearchAsync(new SearchRequest("6204 2RS"), priceVisible: false);

        Assert.Equal((100m, "TRY"), with.Only().Layer(SearchLayer.Exact).Cards.Select(c => (c.ListPrice, c.Currency)).Single());
        Assert.Equal((null, null), without.Only().Layer(SearchLayer.Exact).Cards.Select(c => (c.ListPrice, c.Currency)).Single());
    }

    [Fact]
    public async Task A_layer_pages_with_its_real_total_and_stops_reading_at_a_thousand()
    {
        for (var i = 0; i < SearchEngine.MaxCandidates + 5; i++)
        {
            world.Card("6204 2RS", SabitBilyali, FAG);
        }

        var first = await world.SearchAsync(new SearchRequest("6204 2RS"));
        var last = await world.SearchAsync(new SearchRequest("6204 2RS", Layer: SearchLayer.Exact, Skip: 990, Take: 50));
        var big = await world.SearchAsync(new SearchRequest("6204 2RS", Take: 5000));

        var exact = first.Only().Layer(SearchLayer.Exact);
        Assert.Equal((SearchEngine.MaxCandidates + 5, true, SearchEngine.DefaultTake), (exact.Total, exact.Truncated, exact.Cards.Count));
        var page = Assert.Single(last.Only().Layers);
        Assert.Equal((SearchLayer.Exact, 10), (page.Layer, page.Cards.Count));
        Assert.Equal(SearchEngine.MaxTake, big.Only().Layer(SearchLayer.Exact).Cards.Count);
    }

    [Fact]
    public async Task A_card_in_stock_is_never_cut_off_a_long_layer()
    {
        // 2,005 cards of one key (more than one stock call reads); only the last made (the last by internal code) is in
        // stock (review 08 I2).
        CardRow last = null!;
        for (var i = 0; i < (2 * SearchEngine.MaxCandidates) + 5; i++)
        {
            last = world.Card("6204 2RS", SabitBilyali, FAG);
        }

        world.Stock(last, SearchWorld.Depo1, 3);

        var answer = await world.SearchAsync(new SearchRequest("6204 2RS", SearchWorld.Depo1));

        var exact = answer.Only().Layer(SearchLayer.Exact);
        Assert.Equal(last.Id, exact.Cards[0].Id);
        Assert.Equal(3m, exact.Cards[0].Stock!.Branches.Single().Available);
        Assert.Equal(((2 * SearchEngine.MaxCandidates) + 5, SearchEngine.MaxCandidates, true), (exact.Total, exact.Kept, exact.Truncated));
        Assert.All(exact.Cards.Skip(1), c => Assert.Null(c.Stock));
    }

    [Fact]
    public async Task A_name_in_many_cards_lists_the_stocked_ones_first_and_pages_to_every_match()
    {
        var cards = Enumerable.Range(0, 300).Select(i => world.Card($"LGMT {i:000}", Gres, SKF, name: $"SKF LGMT gres {i:000}")).ToList();
        foreach (var card in cards.Skip(280))
        {
            world.Stock(card, SearchWorld.Depo1, 1);
        }

        var first = await world.SearchAsync(new SearchRequest("lgmt", SearchWorld.Depo1));
        var last = await world.SearchAsync(new SearchRequest("lgmt", SearchWorld.Depo1, Layer: SearchLayer.Text, Group: 0, Skip: 290, Take: 30));

        var text = Assert.Single(first.Groups).Layer(SearchLayer.Text);
        Assert.Equal((300, 300, false), (text.Total, text.Kept, text.Truncated));
        Assert.Equal(cards.Skip(280).Select(c => c.Id), text.Cards.Take(20).Select(c => c.Id));
        Assert.Equal(10, Assert.Single(Assert.Single(last.Groups).Layers).Cards.Count);
    }

    [Fact]
    public async Task A_page_of_one_layer_asks_the_stock_of_that_layer_only()
    {
        world.Card("6204-2RSH", SabitBilyali, SKF);
        world.Card("6204 2RS C3", SabitBilyali, NSK);
        world.Card("6204ZZ", SabitBilyali, NSK);

        await world.SearchAsync(new SearchRequest("6204 2RS", SearchWorld.Depo1, Layer: SearchLayer.Exact, Group: 0));

        Assert.Single(world.LastStockIds);
    }

    [Fact]
    public async Task A_brand_alone_lists_that_brands_cards_under_the_filter_title()
    {
        world.Card("6204 2RS", SabitBilyali, FAG);
        world.Card("6205", SabitBilyali, SKF);

        var answer = await world.SearchAsync(new SearchRequest(null, BrandId: FAG));

        Assert.Equal(SearchKind.Filter, answer.Kind);
        var layer = Assert.Single(Assert.Single(answer.Groups).Layers);
        Assert.Equal((SearchLayer.Filter, 1), (layer.Layer, layer.Total));
        Assert.Equal([("FAG", 1)], answer.BrandFacets.Select(f => (f.Name, f.Count)));
    }

    [Fact]
    public async Task The_chips_narrow_the_layers_and_are_counted_over_every_candidate()
    {
        world.Card("6204-2RSH", SabitBilyali, SKF);
        world.Card("6204 2RS C3", SabitBilyali, NSK);
        world.Card("6204ZZ", SabitBilyali, NSK);

        var all = await world.SearchAsync(new SearchRequest("6204 2RS"));
        var nsk = await world.SearchAsync(new SearchRequest("6204 2RS", BrandId: NSK));
        var c3 = await world.SearchAsync(new SearchRequest("6204 2RS", Classes: ["c3"]));

        Assert.Equal([("NSK", 2), ("SKF", 1)], all.BrandFacets.Select(f => (f.Name, f.Count)));
        Assert.Contains(new SearchClassFacet("MUHUR-2", 2), all.ClassFacets);
        Assert.Empty(nsk.Only().Codes(SearchLayer.Exact));
        Assert.Equal(["6204ZZ"], nsk.Only().Codes(SearchLayer.SameBaseOther));
        Assert.Equal(all.BrandFacets, nsk.BrandFacets);
        Assert.Equal(["6204 2RS C3"], c3.Only().Codes(SearchLayer.SameBaseWithQuery));
        Assert.Empty(c3.Only().Codes(SearchLayer.Exact));
    }

    [Fact]
    public async Task Names_and_parts_of_codes_are_found_only_in_the_text_group()
    {
        world.Card("LGMT 2/1", Gres, SKF, name: "SKF LGMT 2 Gres 1 kg");
        world.Card("6204-2RSH", SabitBilyali, SKF);

        var answer = await world.SearchAsync("lgmt");

        Assert.Equal(SearchKind.Text, answer.Kind);
        var text = Assert.Single(answer.Groups);
        Assert.Null(text.Reading);
        Assert.Equal(["LGMT 2/1"], text.Codes(SearchLayer.Text));
    }

    [Fact]
    public async Task A_belt_code_without_a_length_type_reads_in_each_type_as_labelled_groups()
    {
        world.Card("B 1350 Li", Kayis, SKF);
        world.Card("B 1310 Li", Kayis, FAG);
        world.Card("B 1400 Li", Kayis, NSK);

        var answer = await world.SearchAsync("B 1350");

        Assert.Equal(SearchKind.Belt, answer.Kind);
        Assert.Equal(["Li 1350", "Lw 1350", "La 1350"], answer.Groups.Select(g => g.Reading?.Label));
        Assert.Equal(["B 1350 Li"], answer.Groups[0].Codes(SearchLayer.Exact));
        Assert.Equal(["B 1310 Li"], answer.Groups[1].Codes(SearchLayer.Exact));
        Assert.DoesNotContain(answer.Groups[0].Layers, l => l.Layer == SearchLayer.SameSize);
    }

    [Fact]
    public async Task A_bearing_size_stands_in_for_the_text_search()
    {
        var deep = world.Base("6204", SabitBilyali, 20, 47, 14);
        var other = world.Base("6304", SabitBilyali, 20, 52, 15);
        world.Card("6204 2RS", SabitBilyali, FAG, baseCodeId: deep.Id);
        world.Card("6204", SabitBilyali, ORS, baseCodeId: deep.Id);
        world.Card("6304", SabitBilyali, ORS, baseCodeId: other.Id);

        var answer = await world.SearchAsync("20x47");

        Assert.Equal(SearchKind.Size, answer.Kind);
        var size = Assert.Single(answer.Groups);
        Assert.Equal(["6204", "6204 2RS"], size.Codes(SearchLayer.Dimension));
    }

    [Fact]
    public async Task A_text_shorter_than_two_characters_finds_nothing_and_says_why()
    {
        world.Card("6204 2RS", SabitBilyali, FAG);

        var answer = await world.SearchAsync("6");

        Assert.Empty(answer.Groups);
        Assert.Contains(SearchEngine.TooShort, answer.Notices);
    }

    [Fact]
    public async Task A_size_is_not_read_as_a_code_and_says_nothing_of_affixes()
    {
        // 20x47x14 used to read as base 20 with the unknown affix X47X14 (review 08 M1).
        var deep = world.Base("6204", SabitBilyali, 20, 47, 14);
        world.Card("6204 2RS", SabitBilyali, FAG, baseCodeId: deep.Id);
        world.Card("20", SabitBilyali, ORS);

        var found = await world.SearchAsync("20x47x14");
        var none = await world.SearchAsync("17x1350");

        Assert.Equal(SearchKind.Size, found.Kind);
        Assert.Empty(found.Notices);
        Assert.Equal(["6204 2RS"], Assert.Single(found.Groups).Codes(SearchLayer.Dimension));
        Assert.Empty(none.Notices);
        Assert.Equal(SearchKind.Text, none.Kind);
    }

    [Fact]
    public async Task A_trailing_blank_ends_the_token_being_typed()
    {
        world.Card("6204-2RSH", SabitBilyali, SKF);
        world.Card("6204-2RSL", SabitBilyali, SKF);

        var typing = (await world.SearchAsync("6204 2R")).Only();
        var ended = await world.SearchAsync("6204 2R ");

        Assert.Equal(["6204-2RSH", "6204-2RSL"], typing.Codes(SearchLayer.Exact));
        Assert.Empty(ended.Only().Codes(SearchLayer.Exact));
        Assert.Contains("Ek kodu tanımlı değil: 2R", ended.Notices);
    }

    [Fact]
    public async Task One_character_after_a_full_affix_keeps_its_cards_in_the_first_layer()
    {
        world.Card("6204 2RS", SabitBilyali, FAG);
        world.Card("6204 2RS C3", SabitBilyali, NSK);

        var group = (await world.SearchAsync("6204 2RS D")).Only();

        Assert.Equal(["6204 2RS"], group.Codes(SearchLayer.Exact));
        Assert.Equal(["6204 2RS C3"], group.Codes(SearchLayer.SameBaseWithQuery));
    }

    [Fact]
    public async Task A_full_code_written_is_read_even_when_it_is_another_cards_alternative_code()
    {
        // A supplier code is often another brand's designation (review 08 M4).
        world.Card("6204.2RSR", SabitBilyali, FAG, altCodes: ["6204-2RS"]);
        var koyo = world.Card("6204-2RS", SabitBilyali, Koyo);
        var only = world.Card("6205.2RSR", SabitBilyali, FAG, altCodes: ["F-6205-X"]);

        var answer = await world.SearchAsync("6204 2RS");

        Assert.Equal(SearchKind.Designation, answer.Kind);
        Assert.Null(answer.Resolved);
        var exact = answer.Only().Layer(SearchLayer.Exact).Cards;
        Assert.Equal(["6204-2RS", "6204.2RSR"], exact.Select(c => c.Designation).Order(StringComparer.Ordinal));
        Assert.True(exact.Single(c => c.Id == koyo.Id).SameCode);
        Assert.Equal(SearchResolveKind.None, SearchEndpoints.Resolve(world.Data, "6204 2RS").Kind);
        Assert.Equal([only.Id], SearchEndpoints.Resolve(world.Data, "F 6205 X").ProductIds);
        Assert.Equal(SearchKind.Identifier, (await world.SearchAsync("F-6205-X")).Kind);
    }

    [Fact]
    public async Task The_barcode_of_a_code_read_two_ways_lists_a_labelled_group_per_reading()
    {
        world.Card("6082RS", SabitBilyali, ORS, barcodes: ["8690000000017"]);
        world.Card("6082-RS", SabitBilyali, SKF);
        world.Card("608 2RS", SabitBilyali, FAG);

        var answer = await world.SearchAsync("8690000000017");

        Assert.Equal(SearchKind.Identifier, answer.Kind);
        var groups = answer.Groups.ToDictionary(g => g.Reading!.Label!);
        Assert.Equal(["608 · 2RS", "6082 · RS"], groups.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["6082-RS"], groups["6082 · RS"].Codes(SearchLayer.Exact));
        Assert.Equal(["608 2RS"], groups["608 · 2RS"].Codes(SearchLayer.Exact));
    }

    [Fact]
    public async Task A_card_read_two_ways_is_tentative_in_the_conditional_and_base_layers_of_each_base_code()
    {
        var ors = world.Card("6082RS", SabitBilyali, ORS);

        var bare = (await world.SearchAsync("608")).Only();
        var chip = (await world.SearchAsync(new SearchRequest("608", Classes: ["MUHUR-2"]))).Only();
        var other = (await world.SearchAsync("6082")).Only();
        var conditional = (await world.SearchAsync("608 2RSL")).Only();

        Assert.True(Assert.Single(bare.Layer(SearchLayer.SameBaseWithQuery).Cards, c => c.Id == ors.Id).Tentative);
        Assert.Contains(chip.Layer(SearchLayer.SameBaseWithQuery).Cards, c => c.Id == ors.Id);
        Assert.True(Assert.Single(other.Layer(SearchLayer.SameBaseWithQuery).Cards, c => c.Id == ors.Id).Tentative);
        var swap = Assert.Single(conditional.Layer(SearchLayer.Conditional).Cards, c => c.Id == ors.Id);
        Assert.True(swap.Tentative);
        Assert.StartsWith("Olası", swap.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_group_with_only_an_Olasi_card_in_its_first_layer_comes_after_one_with_a_sure_card()
    {
        // Both base codes have cards, so only the exact layer tells the groups apart (review 08 N4).
        world.Card("6082RS", SabitBilyali, ORS);
        world.Card("6082-RS", SabitBilyali, SKF);
        world.Card("608 ZZ", SabitBilyali, FAG);

        var answer = await world.SearchAsync("6082RS");

        Assert.Equal(["6082 · RS", "608 · 2RS"], answer.Groups.Select(g => g.Reading?.Label));
    }

    [Fact]
    public async Task The_chosen_category_narrows_the_cards_an_identifier_names()
    {
        world.Card("6204 2RS", SabitBilyali, FAG, barcodes: ["8690000000024"]);

        var elsewhere = await world.SearchAsync(new SearchRequest("8690000000024", CategoryId: EgikBilyali));
        var here = await world.SearchAsync(new SearchRequest("8690000000024", CategoryId: SabitBilyali));

        Assert.Empty(elsewhere.Resolved!.Cards);
        Assert.Single(here.Resolved!.Cards);
    }
}
