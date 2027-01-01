using MudBlazor;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>The discount of the customer in the quote editor (CRM-11).</summary>
public sealed partial class QuoteScreenTests
{
    private const string Apply = "Müşteri iskontosunu uygula";
    private const string Locked = "class=\"quote-lines\" inert";
    private static readonly Guid SecondParty = Guid.NewGuid();

    [Fact]
    public async Task A_chosen_card_starts_with_the_discount_of_the_customer_and_says_where_it_comes_from()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);

        Assert.Contains("Marka: SKF", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Miktar", "2");
        await place.Screen.ClickAsync("Kaydet");
        var line = Assert.Single(Assert.Single(place.Created).Lines!);
        Assert.Equal((100m, 5m, 95m, DiscountSource.Brand, "Marka: SKF"), (line.ListPrice, line.DiscountPercent, line.NetPrice, line.DiscountSource, line.DiscountSourceText));
    }

    /// <summary>Another customer changes no line; the button does, and leaves what was typed.</summary>
    [Fact]
    public async Task The_button_gives_the_lines_the_discount_of_the_customer_now_and_leaves_what_was_typed()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.AddAsync(Bearing.Id);
        await place.Screen.TypeAsync("İsk. %", "33", nth: 1);
        Assert.Contains("Elle", await place.HtmlAsync(), StringComparison.Ordinal);

        await ChooseAsync(place, SecondParty);
        Assert.Equal([5m, 33m], Percents(place));
        Assert.Contains("iskontolar olduğu gibi kaldı", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync(Apply);
        Assert.Equal([20m, 33m], Percents(place));
        var html = await place.HtmlAsync();
        Assert.DoesNotContain("iskontolar olduğu gibi kaldı", html, StringComparison.Ordinal);
        Assert.Contains("Genel iskonto", html, StringComparison.Ordinal);
        Assert.Contains("Müşteri iskontosu uygulandı; 1 satır değişti. Elle yazılan 1 satıra dokunulmadı.", place.Toasts);
    }

    /// <summary>The answer comes late: what was typed meanwhile stands, and nothing is saved before it is there.</summary>
    [Fact]
    public async Task A_late_answer_never_lands_on_what_was_typed_meanwhile()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.AddAsync(Bearing.Id);
        await ChooseAsync(place, SecondParty);

        var held = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var pressed = place.Screen.ClickAsync(Apply);
        Assert.Contains(Locked, await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Net fiyat", "60"); // a browser would not let it through
        await place.Screen.TypeAsync("Miktar", "1", nth: 0);
        await place.Screen.TypeAsync("Miktar", "1", nth: 1);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Created);
        Assert.Contains("Müşteri iskontosu okunuyor", await place.HtmlAsync(), StringComparison.Ordinal);

        held.SetResult();
        await pressed;
        Assert.Equal([40m, 20m], Percents(place));
        var html = await place.HtmlAsync();
        Assert.All(["Müşteri iskontosu okunuyor", Locked], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_answer_about_the_customer_before_is_not_applied()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        var held = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var pressed = place.Screen.ClickAsync(Apply);
        await ChooseAsync(place, SecondParty);
        held.SetResult();
        await pressed;

        Assert.Equal([5m], Percents(place));
        Assert.Contains(place.Toasts, t => t.Contains("Müşteri değişti", StringComparison.Ordinal));
    }

    /// <summary>The line of a card starts with what the customer gets who stands there when it is added.</summary>
    [Fact]
    public async Task A_customer_chosen_while_the_card_is_read_is_asked_for_again()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        var held = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var adding = place.AddAsync(Bearing.Id);
        await ChooseAsync(place, SecondParty);
        held.SetResult();
        await adding;

        Assert.Equal([20m], Percents(place));
    }

    [Fact]
    public async Task A_card_is_added_without_a_discount_when_that_cannot_be_read()
    {
        await using var place = Discounting();
        place.Discounts = _ => ApiResult<IReadOnlyList<QuoteCardDiscount>>.Failed(["Olmadı."]);
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);

        Assert.Equal([null], Percents(place));
        Assert.Contains("ürün iskontosuz eklendi", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync(Apply);
        Assert.Contains("Müşteri iskontosu okunamadı: Olmadı.", place.Toasts);
    }

    /// <summary>A read that is only a convenience never keeps the quote: not one without an answer, and not one that throws.</summary>
    [Theory]
    [InlineData("button", true)]
    [InlineData("button", false)]
    [InlineData("discount", true)]
    [InlineData("discount", false)]
    [InlineData("card", true)]
    [InlineData("card", false)]
    [InlineData("alternative", true)]
    [InlineData("alternative", false)]
    public async Task A_read_that_hangs_or_breaks_blocks_neither_the_lines_nor_the_save(string what, bool hangs)
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        var held = place.Hold(what == "card" ? Other.Id : nameof(ICrmClient.GetQuoteDiscountsAsync));
        if (!hangs)
        {
            held.SetException(new System.Text.Json.JsonException("A broken body."));
        }

        var work = what switch { "button" => place.Screen.ClickAsync(Apply), "alternative" => place.AddAlternativeAsync(Priced.Id), _ => place.AddAsync(what == "card" ? Other.Id : Priced.Id) };
        if (hangs)
        {
            await place.UntilWaitingAsync();
            await place.ElapseAsync();
        }

        await work.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var rows = what is "button" or "card" ? 1 : 2;
        await place.UntilAsync(() => place.Screen.Parts<QuoteLineRow>().Count == rows);
        var html = await place.HtmlAsync();
        Assert.DoesNotContain(Locked, html, StringComparison.Ordinal);
        Assert.Equal(what is "discount" or "alternative", html.Contains("ürün iskontosuz eklendi", StringComparison.Ordinal));
        Assert.Equal(what == "card", html.Contains("Ürün eklenemedi:", StringComparison.Ordinal));
        Assert.Equal(what == "button" ? 1 : 0, place.Toasts.Count(t => t.StartsWith("Müşteri iskontosu okunamadı", StringComparison.Ordinal)));

        // The next product does not wait behind it.
        await place.AddAsync(Bearing.Id).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        for (var i = 0; i < place.Screen.Parts<QuoteLineRow>().Select(r => r.Line).Distinct().Count(); i++)
        {
            await place.Screen.TypeAsync("Miktar", "1", nth: i);
        }

        await place.Screen.ClickAsync("Kaydet");
        var lines = Assert.Single(place.Created).Lines!;
        Assert.Equal(rows + 1, lines.Sum(l => 1 + (l.Alternatives?.Count ?? 0)));
        Assert.Equal(5m, lines[^1].DiscountPercent);
    }

    /// <summary>Who does not want to wait gives up: what comes later changes nothing any more.</summary>
    [Theory]
    [InlineData("button")]
    [InlineData("card")]
    [InlineData("alternative")]
    public async Task Who_gives_up_waiting_goes_on_at_once(string what)
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.Screen.TypeAsync("Miktar", "1");
        await ChooseAsync(place, SecondParty);
        var held = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var work = what switch { "button" => place.Screen.ClickAsync(Apply), "alternative" => place.AddAlternativeAsync(Priced.Id), _ => place.AddAsync(Priced.Id) };
        await place.UntilWaitingAsync();
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Created);
        await place.Screen.ClickAsync("Vazgeç");
        await work.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var html = await place.HtmlAsync();
        Assert.All([Locked, "okunuyor"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        Assert.Equal(what != "button", html.Contains("Seçilen ürün eklenmedi.", StringComparison.Ordinal));
        held.SetResult();
        await place.Screen.ClickAsync("Kaydet");
        var line = Assert.Single(Assert.Single(place.Created).Lines!);
        Assert.Equal((5m, 0), (line.DiscountPercent, line.Alternatives?.Count ?? 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_answer_of_the_button_is_dropped_when_the_page_is_left_or_shows_another_quote(bool left)
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        var held = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var pressed = place.Screen.ClickAsync(Apply);
        await (left ? place.Screen.LeaveAsync<QuoteEditorPage>() : place.Screen.RunAsync(() =>
            place.Screen.Root<QuoteEditorPage>().SetParametersAsync(Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(QuoteEditorPage.Id)] = Id }))));
        held.SetResult();
        await pressed;

        Assert.Empty(place.Toasts);
        if (!left)
        {
            Assert.Equal([66.67m, null, null], Percents(place));
            Assert.DoesNotContain(Locked, await place.HtmlAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_alternative_starts_with_the_discount_of_the_customer_too()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.AddAlternativeAsync(Priced.Id);
        await place.UntilAsync(() => place.Screen.Parts<QuoteLineRow>().Count == 2);
        await place.Screen.TypeAsync("Miktar", "1");
        await place.Screen.ClickAsync("Kaydet");

        var other = Assert.Single(Assert.Single(Assert.Single(place.Created).Lines!).Alternatives!);
        Assert.Equal((40m, 5m, 38m, DiscountSource.Brand, "Marka: SKF"), (other.ListPrice, other.DiscountPercent, other.NetPrice, other.DiscountSource, other.DiscountSourceText));
    }

    /// <summary>The first product still stands there without its discount when the second one has its own.</summary>
    [Fact]
    public async Task That_a_discount_could_not_be_read_is_said_until_it_is_applied()
    {
        await using var place = Discounting();
        place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync)).SetException(new InvalidOperationException());
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.AddAsync(Priced.Id);
        Assert.Equal([null, 5m], Percents(place));
        Assert.Contains("ürün iskontosuz eklendi", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync(Apply);
        Assert.DoesNotContain("ürün iskontosuz eklendi", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The list price is missing while the button is pressed: the price typed then gets the rule of the customer now.</summary>
    [Fact]
    public async Task A_line_without_its_list_price_is_named_and_gets_the_discount_with_it()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.Screen.TypeAsync("Liste fiyatı", string.Empty);
        await ChooseAsync(place, SecondParty);
        await place.Screen.ClickAsync(Apply);
        Assert.Contains("Müşteri iskontosu uygulandı; değişen satır yok. Liste fiyatı olmayan 1 satırın iskontosu, fiyatı yazılınca gelir.", place.Toasts);
        await place.Screen.TypeAsync("Liste fiyatı", "200");
        Assert.Equal((20m, 160m, "Genel iskonto"), place.Screen.Parts<QuoteLineRow>().Single().Offer is var offer ? (offer.DiscountPercent, offer.NetPrice, offer.DiscountSourceText) : default);
    }

    /// <summary>The price typed later comes with the discount of the customer before: that is said like for any other line. Free text has none.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_customer_is_said_to_change_no_discount_also_when_it_still_waits(bool card)
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        if (card)
        {
            await place.AddAsync(Bearing.Id);
            await place.Screen.TypeAsync("Liste fiyatı", string.Empty);
        }
        else
        {
            await place.Screen.ClickAsync("Serbest satır");
        }

        await ChooseAsync(place, SecondParty);
        Assert.Equal(card, (await place.HtmlAsync()).Contains("iskontolar olduğu gibi kaldı", StringComparison.Ordinal));
    }

    /// <summary>The list price and then the net price were emptied: nothing was written by hand, and the line is named all the same.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_line_without_any_price_is_named_as_what_it_is(bool typed)
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.Screen.TypeAsync("Liste fiyatı", string.Empty);
        await place.Screen.TypeAsync("Net fiyat", typed ? "75" : string.Empty);
        await ChooseAsync(place, SecondParty);
        await place.Screen.ClickAsync(Apply);
        Assert.Contains(
            "Müşteri iskontosu uygulandı; değişen satır yok." + (typed ? " Elle yazılan 1 satıra dokunulmadı." : " Liste fiyatı olmayan 1 satırın iskontosu, fiyatı yazılınca gelir."),
            place.Toasts);
        await place.Screen.TypeAsync("Liste fiyatı", "200");
        var offer = place.Screen.Parts<QuoteLineRow>().Single().Offer;
        Assert.Equal(typed ? (62.5m, 75m, DiscountSource.Manual) : (20m, 160m, DiscountSource.General), (offer.DiscountPercent, offer.NetPrice, offer.DiscountSource));
    }

    /// <summary>The button did not ask for a product that came while it waited: its line still stands there without a discount.</summary>
    [Fact]
    public async Task The_button_does_not_take_away_the_hint_about_a_product_added_meanwhile()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        var pressed = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var applying = place.Screen.ClickAsync(Apply);
        await place.UntilWaitingAsync();
        place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync)).SetException(new InvalidOperationException());
        await place.AddAsync(Priced.Id);
        pressed.SetResult();
        await applying;

        Assert.Equal([5m, null], Percents(place));
        Assert.Contains("ürün iskontosuz eklendi", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync(Apply);
        Assert.Equal([5m, 5m], Percents(place));
        Assert.DoesNotContain("ürün iskontosuz eklendi", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The draft says the same only when the source of each discount is the same.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_lost_answer_the_source_of_a_discount_counts(bool mine)
    {
        await using var place = new Place(Everything);
        QuoteDetail Said(string source) => Quote() is var quote ? quote with
        {
            Current = quote.Current with { Lines = [quote.Current.Lines[0] with { DiscountPercent = 5m, ListPrice = 100m, NetPrice = 95m, DiscountSource = DiscountSource.Brand, DiscountSourceText = source }] },
        } : null!;
        place.Stored = Said("Marka: SKF");
        place.Answers.Enqueue(Lost());
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Stale]));
        await place.EditAsync(Id);
        await place.Screen.ClickAsync("Kaydet");
        place.Stored = Said(mine ? "Marka: SKF" : "Marka: FAG") is var now ? now with { Current = now.Current with { RowVersion = Newer } } : null!;
        await place.Screen.ClickAsync("Kaydet");

        Assert.All(place.Saved, s => Assert.Equal("Marka: SKF", s.Lines![0].DiscountSourceText));
        Assert.Equal(mine ? 0 : 1, place.Screen.Buttons(ReadAgain).Count);
    }

    [Fact]
    public async Task Without_a_customer_nothing_is_asked_and_the_button_is_off()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await ChooseAsync(place, null);
        await place.AddAsync(Bearing.Id);

        Assert.DoesNotContain(nameof(ICrmClient.GetQuoteDiscountsAsync), place.Calls);
        Assert.Equal([null], Percents(place));
        Assert.True(place.Screen.Button(Apply).Disabled);
    }

    [Fact]
    public async Task The_quote_says_the_source_of_each_discount_in_small()
    {
        await using var place = new Place(CrmPermissions.QuotesView);
        var stored = place.Stored;
        place.Stored = stored with
        {
            Current = stored.Current with { Lines = [stored.Current.Lines[0] with { DiscountSource = DiscountSource.Category, DiscountSourceText = "Kategori: Rulman" }, .. stored.Current.Lines.Skip(1)] },
        };

        Assert.Contains("Kategori: Rulman", await place.ShowAsync(), StringComparison.Ordinal);
    }

    /// <summary>A card without a list price was saved and opened again: the discount that waited for its price waits again, and nothing else changed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_draft_opened_again_changes_nothing_by_itself_and_gives_the_discount_with_the_list_price(bool revision)
    {
        await using var place = Discounting();
        List<QuoteDiscountsRequest> asked = [];
        var answer = place.Discounts;
        place.Discounts = request =>
        {
            asked.Add(request);
            return answer(request);
        };
        place.Stored = Unpriced(revision ? Revised() : Quote());
        await place.EditAsync(Id);
        var request = Assert.Single(asked);
        Assert.Equal(Party, request.PartyId);
        Assert.Equal(new HashSet<Guid> { Bearing.Id, Priced.Id }, request.ProductIds!.ToHashSet());
        Assert.False(place.Screen.Parts<UnsavedLock>().Single().Unsaved);
        Assert.DoesNotContain(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync("Kaydet");
        var stored = Assert.Single(Assert.Single(place.Saved).Lines!);
        Assert.Equal((null, null, null, DiscountSource.None, null), (stored.ListPrice, stored.DiscountPercent, stored.NetPrice, stored.DiscountSource, stored.DiscountSourceText));
        var beside = Assert.Single(stored.Alternatives!);
        Assert.Equal((null, null, null, DiscountSource.None, null), (beside.ListPrice, beside.DiscountPercent, beside.NetPrice, beside.DiscountSource, beside.DiscountSourceText));

        await place.Screen.TypeAsync("Liste fiyatı", "200", nth: 0);
        await place.Screen.TypeAsync("Liste fiyatı", "100", nth: 1);
        Assert.Equal([(5m, 190m, "Marka: SKF"), (5m, 95m, "Marka: SKF")], Prices(place));
        Assert.DoesNotContain(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Single(asked);
    }

    /// <summary>The hint comes with the price that stands there without its discount, and goes when that one is applied.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_discount_that_cannot_be_read_for_a_draft_opened_again_is_said_at_the_list_price(bool breaks)
    {
        await using var place = Discounting();
        place.Stored = Unpriced(Quote());
        var gate = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var answer = place.Discounts;
        if (breaks)
        {
            gate.SetException(new InvalidOperationException());
        }
        else
        {
            place.Discounts = _ => ApiResult<IReadOnlyList<QuoteCardDiscount>>.Failed(["Olmadı."]);
            gate.SetResult();
        }

        await place.EditAsync(Id);
        place.Discounts = answer;
        Assert.DoesNotContain(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Liste fiyatı", "200", nth: 0);
        Assert.Contains(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync(Apply);
        Assert.Equal((5m, 190m, "Marka: SKF"), Prices(place).First());
        Assert.DoesNotContain(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Liste fiyatı", "100", nth: 1);
        Assert.Equal((5m, 95m, "Marka: SKF"), Prices(place).Last());
        Assert.DoesNotContain(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The page is there before the answer, which then changes no price typed meanwhile; the line without one still gets its discount.</summary>
    [Fact]
    public async Task A_discount_that_comes_after_the_list_price_was_typed_is_said_and_changes_no_price()
    {
        await using var place = Discounting();
        var (gate, opening) = await OpenHeldAsync(place);
        await place.Screen.TypeAsync("Liste fiyatı", "200", nth: 0);
        Assert.Contains(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);

        gate.SetResult();
        await opening;
        Assert.Equal((null, 200m, null), Prices(place).First());
        Assert.Contains(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Liste fiyatı", "100", nth: 1);
        Assert.Equal((5m, 95m, "Marka: SKF"), Prices(place).Last());
        await place.Screen.ClickAsync(Apply);
        Assert.Equal((5m, 190m, "Marka: SKF"), Prices(place).First());
        Assert.DoesNotContain(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_late_discount_leaves_a_percent_and_a_net_price_typed_by_hand()
    {
        await using var place = Discounting();
        var (gate, opening) = await OpenHeldAsync(place);
        await place.Screen.TypeAsync("İsk. %", "33", nth: 0);
        await place.Screen.TypeAsync("Net fiyat", "60", nth: 1);
        gate.SetResult();
        await opening;
        await place.Screen.TypeAsync("Liste fiyatı", "100", nth: 0);
        await place.Screen.TypeAsync("Liste fiyatı", "100", nth: 1);

        Assert.Equal([(33m, 67m, null), (40m, 60m, null)], Prices(place));
        Assert.DoesNotContain(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The discount of the customer before is not given: the price typed then says that it has none.</summary>
    [Fact]
    public async Task A_late_discount_of_the_customer_before_is_dropped()
    {
        await using var place = Discounting();
        var (gate, opening) = await OpenHeldAsync(place);
        await ChooseAsync(place, SecondParty);
        gate.SetResult();
        await opening;
        await place.Screen.TypeAsync("Liste fiyatı", "200", nth: 0);

        Assert.Equal((null, 200m, null), Prices(place).First());
        Assert.Contains(NoDiscount, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>"uygula" was quicker: the answer of the opening does not go over it.</summary>
    [Fact]
    public async Task A_late_discount_does_not_replace_the_one_that_was_applied()
    {
        await using var place = Discounting();
        var (gate, opening) = await OpenHeldAsync(place);
        await ChooseAsync(place, SecondParty);
        await place.Screen.ClickAsync(Apply).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await ChooseAsync(place, Party);
        gate.SetResult();
        await opening;
        await place.Screen.TypeAsync("Liste fiyatı", "200", nth: 0);

        Assert.Equal((20m, 160m, "Genel iskonto"), Prices(place).First());
    }

    /// <summary>Lines with a list price, with a net price alone, and free text wait for nothing.</summary>
    [Fact]
    public async Task A_draft_in_which_no_discount_waits_asks_for_none()
    {
        await using var place = Discounting();
        var quote = Quote();
        place.Stored = quote with
        {
            Current = quote.Current with { Lines = [.. quote.Current.Lines, quote.Current.Lines[0] with { Id = Guid.NewGuid(), ListPrice = null, DiscountPercent = null, NetPrice = 75m, Alternatives = [] }] },
        };
        await place.EditAsync(Id);

        Assert.DoesNotContain(nameof(ICrmClient.GetQuoteDiscountsAsync), place.Calls);
        Assert.Equal((null, 75m, null), Prices(place).Last());
    }

    private const string NoDiscount = "Müşteri iskontosu okunamadı";

    /// <summary>One line of a card with an alternative of another one, both without any price.</summary>
    private static QuoteDetail Unpriced(QuoteDetail quote)
    {
        var line = quote.Current.Lines[0] with { ListPrice = null, DiscountPercent = null, NetPrice = null };
        var other = line with { Id = Guid.NewGuid(), ProductId = Priced.Id, Code = "RLM-3", Description = "6205", Alternatives = [] };
        return quote with { Current = quote.Current with { Lines = [line with { Alternatives = [other] }] } };
    }

    /// <summary>The draft without prices stands on the page while the answer about its discounts is on its way.</summary>
    private static async Task<(TaskCompletionSource Gate, Task Opening)> OpenHeldAsync(Place place)
    {
        await place.EditAsync(null, Party);
        place.Stored = Unpriced(Quote());
        var gate = place.Hold(nameof(ICrmClient.GetQuoteDiscountsAsync));
        var opening = place.Screen.RunAsync(() => place.Screen.Root<QuoteEditorPage>().SetParametersAsync(
            Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(QuoteEditorPage.Id)] = Id })));
        await place.UntilAsync(() => place.Screen.Parts<QuoteLineRow>().Count == 2);
        return (gate, opening);
    }

    private static IEnumerable<(decimal? Percent, decimal? Net, string? Source)> Prices(Place place) =>
        place.Screen.Parts<QuoteLineRow>().Select(r => (r.Offer.DiscountPercent, r.Offer.NetPrice, r.Offer.DiscountSourceText));

    /// <summary>The first customer has 5 % on the brand, every other one 20 % on everything.</summary>
    private static Place Discounting() => new(Everything)
    {
        Discounts = asked => ApiResult<IReadOnlyList<QuoteCardDiscount>>.Success(
        [
            .. asked.ProductIds!.Distinct().Select(id => asked.PartyId == Party ? new QuoteCardDiscount(id, 5.00m, DiscountSource.Brand, "Marka: SKF") : new(id, 20m, DiscountSource.General, "Genel iskonto")),
        ]),
    };

    private static Task ChooseAsync(Place place, Guid? party) => place.Screen.RunAsync(() => place.Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(
        party is { } id ? new PartyListItem(id, "C-000008", "Başka Firma", PartyKind.Company, true, false, true) : null));

    private static IEnumerable<decimal?> Percents(Place place) => place.Screen.Parts<QuoteLineRow>().Select(r => r.Offer.DiscountPercent);
}
