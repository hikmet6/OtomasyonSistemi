using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>The quote editor and the quote, drawn whole (CRM-04).</summary>
public sealed partial class QuoteScreenTests
{
    private const string Stale = "Teklif siz düzenlerken başka biri tarafından değiştirildi; son halini okuyun.";
    private const string Changed = "Teklif bu arada değişti; son haline bakıp yeniden deneyin.";
    private const string ReadAgain = "Son halini oku";
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly Guid Piece = Guid.NewGuid();
    private static readonly Guid Box = Guid.NewGuid();
    private static readonly Guid Brand = Guid.NewGuid();
    private static readonly byte[] Opened = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly byte[] OfQuote = [9, 2, 3, 4, 5, 6, 7, 8];
    private static readonly byte[] Newer = [2, 2, 3, 4, 5, 6, 7, 8];
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 11, 30, 0, TimeSpan.Zero);
    private static readonly ContactInfo Ali = new(Guid.NewGuid(), Party, "Ali Veli", "Satın alma", null, null, null, null, true, Opened);
    private static readonly ContactInfo Ece = Ali with { Id = Guid.NewGuid(), FullName = "Ece Yeni", Role = null };
    private static readonly ProductSummary Bearing = Card("RLM-1", "6204 2RS", 100m, "USD");
    private static readonly ProductSummary Other = Card("RLM-2", "6204 ZZ", null, null);

    private static readonly ProductSummary Priced = Card("RLM-3", "6205", 40m, "USD");

    private static readonly string[] Everything =
    [
        CrmPermissions.QuotesView, CrmPermissions.QuotesManage, CrmPermissions.ContactsView, CrmPermissions.ContactsManage,
        PartiesPermissions.PartiesView, PartiesPermissions.PartiesManage, CatalogPermissions.ProductsView,
    ];

    [Fact]
    public async Task A_new_quote_starts_with_the_customer_of_the_address_and_both_ways_of_typing_a_price_work()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(null, Party);
        Assert.Contains("Çelik Rulman", place.Screen.Parts<PartyPicker>().Single().Value!.Title, StringComparison.Ordinal);

        await place.AddAsync(Bearing.Id);
        await place.Screen.TypeAsync("Miktar", "2");
        await place.Screen.TypeAsync("İsk. %", "12,5");
        Assert.Contains("175,00 USD", await place.HtmlAsync(), StringComparison.Ordinal); // 2 × 87,50
        await place.Screen.TypeAsync("Net fiyat", "80");
        await place.Screen.TypeAsync("Liste fiyatı", "200");
        Assert.Contains("320,00 USD", await place.HtmlAsync(), StringComparison.Ordinal); // 20 % of the new list price
        await place.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(place.Created);
        var line = Assert.Single(sent.Lines!);
        Assert.Equal((Party, Bearing.Id, 2m, Piece, "USD"), (sent.PartyId, line.ProductId!.Value, line.Quantity, line.UnitId, line.Currency));
        Assert.Equal((200m, 20m, 160m, 20m), (line.ListPrice, line.DiscountPercent, line.NetPrice, line.VatRate));
        Assert.EndsWith($"/teklifler/{Id}", place.Address, StringComparison.Ordinal);
    }

    /// <summary>The quote is not written twice: the same form goes again with the same key.</summary>
    [Fact]
    public async Task After_a_lost_answer_a_new_quote_goes_with_the_same_key()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        await place.EditAsync(null, Party);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Contains("Sunucuya ulaşılamadı.", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync("Kaydet");

        Assert.Equal(2, place.Created.Count);
        Assert.NotNull(place.Created[0].IdempotencyKey);
        Assert.Equal(place.Created[0].IdempotencyKey, place.Created[1].IdempotencyKey);
    }

    /// <summary>An answer nobody could read: the form keeps the key that finds the quote again, so the page is not to be loaded anew.</summary>
    [Fact]
    public async Task After_an_unreadable_answer_a_new_quote_is_to_be_saved_again_from_its_form()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed(await ApiHttpTests.AnsweredAsync(System.Net.HttpStatusCode.OK, "<html>Misafir ağı</html>")));
        await place.EditAsync(null, Party);
        await place.Screen.ClickAsync("Kaydet");

        var html = await place.HtmlAsync();
        Assert.All(["Sunucudan okunabilir bir yanıt gelmedi.", "Teklif kaydedilmiş olabilir."], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("Sayfayı yenileyin", html, StringComparison.Ordinal);
    }

    /// <summary>Another form would be another quote, and none is ever deleted (M-9).</summary>
    [Fact]
    public async Task After_a_lost_answer_a_new_quote_may_be_there_already()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed(["Olmaz."]));
        await place.EditAsync(null, Party);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Contains("Teklif kaydedilmiş olabilir.", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync("Kaydet");
        Assert.DoesNotContain("Teklif kaydedilmiş olabilir.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The second product is read first: the quote is not saved without the first, and the lines stand as they were chosen.</summary>
    [Fact]
    public async Task A_save_waits_for_the_products_that_are_still_read()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(null, Party);
        var (first, second) = (place.Hold(Bearing.Id), place.Hold(Other.Id));
        var one = place.AddAsync(Bearing.Id);
        var two = place.AddAsync(Other.Id);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Created);
        Assert.Contains("Seçilen ürün okunuyor", await place.HtmlAsync(), StringComparison.Ordinal);

        second.SetResult();
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Created);
        first.SetResult();
        await Task.WhenAll(one, two);
        Assert.DoesNotContain("Seçilen ürün okunuyor", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Miktar", "1");
        await place.Screen.TypeAsync("Miktar", "2", nth: 1);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Equal([Bearing.Id, Other.Id], Assert.Single(place.Created).Lines!.Select(l => l.ProductId!.Value));
    }

    /// <summary>A product that comes while the form is on its way does not change it: sent again after a lost answer it is the same form.</summary>
    [Fact]
    public async Task A_product_chosen_during_a_save_does_not_change_the_sent_form()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        await place.EditAsync(null, Party);
        var saving = place.Hold(nameof(ICrmClient.CreateQuoteAsync));
        var save = place.Screen.ClickAsync("Kaydet");
        await place.AddAsync(Bearing.Id);
        saving.SetResult();
        await save;
        Assert.Contains("yeniden seçin", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Equal(place.Created[0].IdempotencyKey, place.Created[1].IdempotencyKey);
        Assert.All(place.Created, sent => Assert.Empty(sent.Lines!));
    }

    /// <summary>The quote was left, or another one opened, before the answer: nothing goes on for the one that is gone.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_after_the_page_was_left_moves_nobody(bool save)
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        var held = save ? place.Hold(nameof(ICrmClient.SaveQuoteDraftAsync)) : place.Hold(Other.Id);
        var work = save ? place.Screen.ClickAsync("Kaydet") : place.AddAsync(Other.Id);
        await place.Screen.LeaveAsync<QuoteEditorPage>();
        held.SetResult();
        await work;
        Assert.EndsWith("/duzenle", place.Address, StringComparison.Ordinal);
        Assert.Empty(place.Screen.Service<ISnackbar>().ShownSnackbars);
    }

    [Fact]
    public async Task The_persons_of_the_customer_before_come_too_late()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        var late = place.Hold(nameof(ICrmClient.GetContactsAsync));
        var picker = place.Screen.Parts<PartyPicker>().Single();
        var chosen = place.Screen.RunAsync(() => picker.ValueChanged.InvokeAsync(new PartyListItem(Guid.NewGuid(), "C-9", "Başka", PartyKind.Company, true, false, true)));
        await place.Screen.RunAsync(() => picker.ValueChanged.InvokeAsync(null));
        late.SetResult();
        await chosen;
        Assert.DoesNotContain("Ali Veli", string.Join(' ', place.Screen.Parts<MudSelectItem<Guid?>>().Select(i => i.Value?.ToString())), StringComparison.Ordinal);
        Assert.DoesNotContain(place.Screen.Parts<MudSelectItem<Guid?>>(), i => i.Value == Ali.Id);
    }

    [Fact]
    public async Task An_alternative_is_added_through_the_page_and_follows_the_unit_of_its_line()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        await place.AddAlternativeAsync(Other.Id);
        await place.UntilAsync(() => place.Screen.Parts<QuoteLineRow>().Count == 2);
        await place.Screen.TypeAsync("Net fiyat", "7", nth: 1);
        var unit = place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Birim");
        await place.Screen.RunAsync(() => unit.ValueChanged.InvokeAsync(Box));
        await place.Screen.TypeAsync("Miktar", "1");
        await place.Screen.ClickAsync("Kaydet");

        var line = Assert.Single(Assert.Single(place.Created).Lines!);
        Assert.Equal((Box, 1000m, Other.Id, 70m), (line.UnitId, line.ListPrice, line.Alternatives!.Single().ProductId, line.Alternatives!.Single().NetPrice));
    }

    [Fact]
    public async Task Free_text_takes_the_typed_name_and_the_discount_is_shown_on_the_pdf_when_ticked()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single(b => b.Label == "PDF'te iskonto gösterilsin").ValueChanged.InvokeAsync(true));
        await place.Screen.ClickAsync("Serbest satır");
        Assert.Equal(4, place.Screen.Parts<QuoteLineRow>().Count);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Contains("düzeltilecek yer: Satır 3.", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.RunAsync(() => { place.Screen.Parts<QuoteLineRow>()[^1].Line.Description = "Nakliye"; return Task.CompletedTask; });
        await place.Screen.TypeAsync("Miktar", "1", nth: 2);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Last(s => s.Label == "Birim").ValueChanged.InvokeAsync(Piece));
        await place.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(place.Saved);
        Assert.Equal((true, "Nakliye"), (sent.ShowDiscount, sent.Lines![2].Description));
    }

    /// <summary>The customer box is far above the lines: both are named.</summary>
    [Fact]
    public async Task Everything_that_is_wrong_is_named()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(null, Party);
        await place.Screen.RunAsync(() => place.Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(null));
        await place.AddAsync(Bearing.Id);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Contains("düzeltilecek yer: Müşteri, Satır 1.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_card_that_cannot_be_quoted_is_not_taken(bool quotable)
    {
        await using var place = new Place(Everything) { NewParty = Firm(Guid.NewGuid(), "Yeni Firma") with { IsCustomer = false, IsCandidate = quotable } };
        await place.EditAsync(Id);
        var adding = place.Screen.ClickAsync("Yeni aday");
        await place.Screen.TypeAsync("Unvan", "Yeni Firma");
        await place.PressInWindowAsync("Kaydet");
        await adding;
        Assert.Equal(quotable ? "Yeni Firma" : "Çelik Rulman", place.Screen.Parts<PartyPicker>().Single().Value!.Title);
    }

    /// <summary>The rate comes with the zeros it is stored with; the box says it as anybody would write it, and it is the same number.</summary>
    [Theory]
    [InlineData("43.250000", "43,25")]
    [InlineData("43.123456", "43,123456")]
    public async Task A_suggested_rate_stands_in_its_box_without_trailing_zeros(string stored, string shown)
    {
        var rate = decimal.Parse(stored, System.Globalization.CultureInfo.InvariantCulture);
        await using var place = new Place(Everything) { Rates = [new("USD", rate, Now), new("EUR", rate, Now)] };
        await place.EditAsync(Id);
        await place.Screen.ClickAsync("Kullan");
        await place.Screen.ClickAsync("Kullan");
        Assert.Equal([shown, shown], Boxes(place));
        await place.Screen.ClickAsync("Kaydet");
        Assert.Equal((rate, rate), (Assert.Single(place.Saved).InfoRateUsd, place.Saved[0].InfoRateEur));

        await using var again = new Place(Everything) { Stored = Quote() with { Current = Quote().Current with { InfoRateUsd = rate, InfoRateEur = rate } } };
        await again.EditAsync(Id);
        Assert.Equal([shown, shown], Boxes(again));

        static string?[] Boxes(Place place) =>
            [.. place.Screen.Parts<NumberBox>().Where(b => b.Label!.EndsWith("kuru (bilgi)", StringComparison.Ordinal)).Select(b => b.GetState(x => x.Text))];
    }

    [Fact]
    public async Task The_general_rate_is_suggested_at_the_information_rates()
    {
        await using var place = new Place(Everything) { Rates = [new("USD", 41.2m, Now)] };
        await place.EditAsync(Id);
        Assert.Contains("Genel kur: 41,20 (01.01.2027)", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync("Kaydet");
        await place.Screen.ClickAsync("Kullan");
        await place.Screen.ClickAsync("Kaydet");
        Assert.Equal([null, 41.2m], place.Saved.Select(s => s.InfoRateUsd));
    }

    [Fact]
    public async Task Opening_and_saving_a_draft_changes_no_number_and_nests_the_alternatives()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        var rows = place.Screen.Parts<QuoteLineRow>();
        Assert.Equal(["1", "1", "2"], rows.Select(r => r.Number));
        Assert.Same(rows[0].Line, rows[1].Line);
        Assert.Contains("quote-row-alternative", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.TypeAsync("Konu", "Yıllık bakım");
        await place.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(place.Saved);
        Assert.Equal(("Yıllık bakım", Opened, false, Ali.Id), (sent.Subject, sent.RowVersion, sent.ShowDiscount, sent.ContactId));
        Assert.Equal((3m, 66.67m, 1m), (sent.Lines![0].ListPrice, sent.Lines![0].DiscountPercent, sent.Lines![0].NetPrice));
        Assert.Equal(("Muadil", 60m), (Assert.Single(sent.Lines![0].Alternatives!).Description, sent.Lines![0].Alternatives![0].NetPrice));
    }

    [Fact]
    public async Task A_number_nobody_can_read_or_a_product_not_added_stops_the_save()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        await place.Screen.TypeAsync("Net fiyat", "12,5x");
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Saved);

        await place.Screen.TypeAsync("Net fiyat", "2");
        await place.Screen.TypeAsync("Miktar", string.Empty);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Saved);
        Assert.Contains("düzeltilecek yer: Satır 1", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.TypeAsync("Miktar", "3");
        await place.Screen.ClickAsync("Kaydet");
        Assert.Equal(3m, Assert.Single(place.Saved).Lines![0].Quantity);
    }

    [Fact]
    public async Task Refused_fields_stand_at_their_boxes_and_open_the_folded_part()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed(new ApiResult
        {
            Errors = ["Fiyat yanlış.", "Ödeme uzun."],
            Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].alternatives[0].netPrice"] = ["Fiyat yanlış."], ["paymentTerms"] = ["Ödeme uzun."] },
        }));
        await place.EditAsync(Id);
        Assert.False(place.Screen.Parts<MudCollapse>().Single().Expanded);
        await place.Screen.ClickAsync("Kaydet");

        Assert.Equal("Fiyat yanlış.", place.Screen.Parts<QuoteLineRow>()[1].Offer.ErrorOf("netPrice"));
        Assert.True(place.Screen.Parts<MudCollapse>().Single().Expanded);
        Assert.Contains("Ödeme uzun.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Screen.Buttons(ReadAgain));
    }

    [Fact]
    public async Task A_stale_draft_keeps_what_was_typed_and_can_be_opened_again()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Stale]));
        await place.EditAsync(Id);
        await place.Screen.TypeAsync("Konu", "Benim yazdığım");
        await place.Screen.ClickAsync("Kaydet");
        var html = await place.HtmlAsync();
        Assert.All([Stale, "Benim yazdığım"], text => Assert.Contains(text, html, StringComparison.Ordinal));

        Assert.Empty(place.Screen.Buttons("Teklifi yeniden aç")); // that is what the page of a closed quote offers
        await place.AnswerAsync(ReadAgain, ReadAgain);
        Assert.DoesNotContain("Benim yazdığım", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>While the draft is read again the old form is gone, and a text nobody could read goes with it.</summary>
    [Fact]
    public async Task A_draft_opened_again_shows_nothing_of_the_old_form_meanwhile()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Stale]));
        await place.EditAsync(Id);
        await place.Screen.ClickAsync("Kaydet");
        await place.Screen.TypeAsync("USD kuru", "4o");
        var reading = place.Hold(nameof(ICrmClient.GetQuoteAsync));
        var opening = place.AnswerAsync(ReadAgain, ReadAgain);
        for (var i = 0; i < 200 && place.Calls.Count(c => c == nameof(ICrmClient.GetQuoteAsync)) < 2; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Empty(place.Screen.Buttons("Serbest satır"));
        reading.SetResult();
        await opening;
        Assert.False(place.Screen.Service<UnreadNumbers>().Any(null));
        await place.Screen.ClickAsync("Kaydet");
        Assert.Equal(2, place.Saved.Count);
    }

    /// <summary>The first save arrived, the changed second one was refused, and neither answer came: nobody else changed the draft.</summary>
    [Fact]
    public async Task Two_lost_answers_in_a_row_are_both_remembered()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        place.Answers.Enqueue(Lost());
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Stale]));
        await place.EditAsync(Id);
        await place.Screen.TypeAsync("Konu", "Bakım");
        await place.Screen.ClickAsync("Kaydet");
        place.Stored = place.Stored with { Current = place.Stored.Current with { Subject = "Bakım", RowVersion = Newer } };
        await place.Screen.TypeAsync("Konu", "Yıllık bakım");
        await place.Screen.ClickAsync("Kaydet");
        await place.Screen.ClickAsync("Kaydet");

        Assert.Equal(4, place.Saved.Count);
        Assert.Equal(("Yıllık bakım", Newer), (place.Saved[^1].Subject, place.Saved[^1].RowVersion));
        Assert.EndsWith($"/teklifler/{Id}", place.Address, StringComparison.Ordinal);
    }

    /// <summary>The first save did arrive: the refusal is its own doing, not somebody else's.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_lost_answer_the_draft_that_says_the_same_is_saved(bool mine)
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Stale]));
        await place.EditAsync(Id);
        await place.Screen.TypeAsync("Konu", "Bakım");
        await place.Screen.ClickAsync("Kaydet");
        place.Stored = place.Stored with { Current = place.Stored.Current with { Subject = mine ? "Bakım" : "Başkası", RowVersion = Newer } };
        await place.Screen.ClickAsync("Kaydet");

        Assert.Equal(2, place.Saved.Count);
        Assert.Equal(mine, place.Address.EndsWith($"/teklifler/{Id}", StringComparison.Ordinal));
        Assert.Equal(mine ? 0 : 1, place.Screen.Buttons(ReadAgain).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Leaving_with_something_unsaved_asks(bool sure)
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        var guard = place.Screen.Parts<UnsavedLock>().Single();
        Assert.False(guard.Unsaved);
        await place.Screen.TypeAsync("Konu", "Bakım");
        guard = place.Screen.Parts<UnsavedLock>().Single();
        Assert.True(guard.Unsaved);

        var left = false;
        var asked = place.Screen.RunAsync(async () => left = await guard.MayLeave());
        await place.PressInWindowAsync(sure ? "Kaydetmeden çık" : "Vazgeç");
        await asked;
        Assert.Equal(sure, left);
    }

    [Fact]
    public async Task Who_may_not_see_the_persons_keeps_the_one_on_the_quote()
    {
        await using var place = new Place(CrmPermissions.QuotesView, CrmPermissions.QuotesManage, PartiesPermissions.PartiesView, CatalogPermissions.ProductsView);
        await place.EditAsync(Id);
        Assert.Contains("Ali Veli", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Screen.Buttons("Yeni kişi"));
        Assert.Empty(place.Screen.Buttons("Yeni aday"));
        await place.Screen.ClickAsync("Kaydet");

        Assert.Null(Assert.Single(place.Saved).ContactId);
        Assert.DoesNotContain(nameof(ICrmClient.GetContactsAsync), place.Calls);
    }

    [Fact]
    public async Task A_new_person_is_written_and_chosen()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(null, Party);
        var adding = place.Screen.ClickAsync("Yeni kişi");
        await place.WindowAsync();
        await place.Screen.TypeAsync("Ad soyad", "Ece Yeni");
        await place.PressInWindowAsync("Kaydet");
        await adding;

        Assert.Contains("Ece Yeni", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(2, place.Calls.Count(c => c == nameof(ICrmClient.GetContactsAsync)));
        await place.Screen.ClickAsync("Kaydet");
        Assert.Equal(Ece.Id, Assert.Single(place.Created).ContactId);
    }

    /// <summary>Without Price.View the card comes without its list price: the user writes the price, and no discount is put on nothing.</summary>
    [Fact]
    public async Task Who_may_not_see_prices_gets_a_line_without_one_and_writes_it()
    {
        await using var place = Discounting();
        await place.EditAsync(null, Party);
        await place.AddAsync(Other.Id);
        Assert.Equal((null, null, null, DiscountSource.None), place.Screen.Parts<QuoteLineRow>().Single().Offer is var offer
            ? (offer.ListPrice, offer.DiscountPercent, offer.NetPrice, offer.DiscountSource) : default);
        await place.Screen.TypeAsync("Miktar", "1");
        await place.Screen.TypeAsync("Net fiyat", "70");
        await place.Screen.ClickAsync("Kaydet");
        var line = Assert.Single(Assert.Single(place.Created).Lines!);
        Assert.Equal((null, null, 70m, DiscountSource.None), (line.ListPrice, line.DiscountPercent, line.NetPrice, line.DiscountSource));
    }

    /// <summary>A revision of a quote that was ordered whole begins without a line.</summary>
    [Fact]
    public async Task The_editor_opened_to_send_says_that_there_is_no_line()
    {
        await using var place = new Place(Everything);
        place.Stored = place.Stored with { Current = place.Stored.Current with { Lines = [] } };
        await place.EditAsync(Id, query: "?gonder=true");
        Assert.Contains("Göndermek için düzeltilecek yer: Kalemler (en az bir satır gerekli).", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Cari kartı")]
    [InlineData(false, "Teklifler")]
    public async Task The_way_back_goes_where_the_user_came_from(bool fromCard, string text)
    {
        await using var place = new Place(Everything);
        await place.EditAsync(null, fromCard ? Party : null);
        var back = place.Screen.Button(text);
        Assert.Equal(fromCard ? CrmTexts.CardAddress(Party) : "/teklifler", back.Href);
    }

    /// <summary>The menu does not wait for the window, so nobody else would hear of a failure.</summary>
    [Fact]
    public async Task A_failure_in_adding_an_alternative_is_not_swallowed()
    {
        await using var place = new Place(Everything) { WindowsFail = true };
        await place.EditAsync(null, Party, guarded: true);
        await place.AddAsync(Bearing.Id);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudMenu>()[^1].OpenMenuAsync(new()));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudMenuItem>().First(i => i.Icon == Icons.Material.Filled.CompareArrows).OnClick.InvokeAsync(new()));
        await place.UntilAsync(() => place.Screen.Parts<QuoteEditorPage>().Count == 0);
    }

    [Fact]
    public async Task A_quote_that_became_full_says_what_was_not_added()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(null, Party);
        await place.AddAsync(Bearing.Id);
        var adding = place.AddAlternativeAsync(Other.Id, () =>
        {
            var line = place.Screen.Parts<QuoteLineRow>()[0].Line;
            while (line.Alternatives.Count < QuoteLimits.Lines - 1)
            {
                line.AddAlternative("Muadil");
            }
        });
        await adding;
        await place.UntilAsync(() => place.HtmlAsync().GetAwaiter().GetResult().Contains("teklifte yer kalmadı", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_alternative_is_chosen_among_the_equivalents_in_the_unit_of_its_line()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        var row = place.Screen.Parts<QuoteLineRow>()[0];
        var cards = new QuoteCards(place.Screen.Service<ISearchClient>(), place.Screen.Service<ICatalogClient>());
        await place.Screen.RunAsync(cards.LoadAsync);
        IDialogReference window = null!;
        await place.Screen.RunAsync(async () => window = await place.Screen.Service<IDialogService>().ShowAsync<QuoteAlternativeDialog>(
            "Alternatif ekle", new DialogParameters { [nameof(QuoteAlternativeDialog.Line)] = row.Line, [nameof(QuoteAlternativeDialog.Cards)] = cards }));

        Assert.Contains("6204 ZZ", await place.WindowsAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync("Serbest metin olarak ekle");
        Assert.Contains("Önce ürünün adını yazın.", await place.WindowsAsync(), StringComparison.Ordinal);
        await place.Screen.RunAsync(() => place.Screen.Parts<ProductPicker>()[^1].Picked.InvokeAsync(Other.Id));

        Assert.Equal("RLM-2", Assert.IsType<QuoteCard>((await window.Result)!.Data).Code);
    }

    [Fact]
    public async Task A_quote_that_was_sent_or_closed_is_shown_instead_of_edited()
    {
        await using var place = new Place(Everything);
        place.Stored = place.Stored with { Current = place.Stored.Current with { SentAt = Now } };
        await place.EditAsync(Id);
        Assert.EndsWith($"/teklifler/{Id}", place.Address, StringComparison.Ordinal);
        Assert.Empty(place.Screen.Buttons("Kaydet"));
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(true, true, 0)]
    public async Task The_quote_shows_its_lines_and_totals_and_offers_to_edit_only_an_open_draft(bool manages, bool sent, int edits)
    {
        await using var place = new Place([CrmPermissions.QuotesView, .. manages ? [CrmPermissions.QuotesManage] : Array.Empty<string>()]);
        place.Stored = place.Stored with { Current = place.Stored.Current with { SentAt = sent ? Now : null, InfoRateUsd = 40m } };
        var html = await place.ShowAsync();

        Assert.All(
            ["TKL-000001", "Taslak", "Çelik Rulman", "Ali Veli", "Alt.", "Muadil", "2,00 USD", "2,40 USD", "96,00 TL", "bilgi amaçlıdır", "İç not (müşteri görmez)", "Oluşturuldu · Ayşe Kaya"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Contains("data-label=\"Net\"", html, StringComparison.Ordinal); // a phone's card names its numbers
        Assert.Equal(edits, place.Screen.Buttons("Düzenle").Count);
    }

    /// <summary>The actions follow the right, the status and the order that is cut; an old revision is only read.</summary>
    [Theory]
    [InlineData("draft", "Düzenle", "Gönderildi olarak işaretle", "Kapat")]
    [InlineData("sent", "Revize et", "Kapat")]
    [InlineData("revised", "Düzenle", "Gönderildi olarak işaretle", "Taslağı sil", "Kapat")]
    [InlineData("closed", "Yeniden aç")]
    [InlineData("pending")]
    [InlineData("sent, seen only")]
    public async Task The_buttons_follow_the_status_and_the_rights(string state, params string[] offered)
    {
        await using var place = new Place(state.EndsWith("only", StringComparison.Ordinal) ? [CrmPermissions.QuotesView] : [CrmPermissions.QuotesView, CrmPermissions.QuotesManage]);
        place.Stored = state switch
        {
            "draft" => Quote(),
            "revised" => Revised(),
            "closed" => Sent() with { CloseKind = QuoteCloseKind.Lost, LossReason = QuoteLossReason.Price, CloseNote = "Pahalı bulundu", Status = QuoteStatus.Lost },
            "pending" => Sent() with { Orders = [new(Guid.NewGuid(), 1, QuoteOrderState.Pending, null, null, Guid.NewGuid(), null, false, null, Now, null, [])] },
            _ => Sent(),
        };
        var html = await place.ShowAsync();
        string[] all = ["Düzenle", "Gönderildi olarak işaretle", "Revize et", "Taslağı sil", "Kapat", "Yeniden aç"];
        Assert.Equal(offered, all.Where(b => place.Screen.Buttons(b).Count > 0));
        Assert.Equal(state == "revised", html.Contains("R2 taslağı var", StringComparison.Ordinal));
        Assert.Equal(state == "closed", html.Contains("Kaybedildi · neden: Fiyat", StringComparison.Ordinal) && html.Contains("Pahalı bulundu", StringComparison.Ordinal));
        Assert.Equal(state == "pending", html.Contains("Yarım kalan bir sipariş var", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sending_says_what_it_does_and_goes_with_the_version_of_the_revision(bool sure)
    {
        await using var place = new Place(Everything) { Acted = Sent() };
        await place.ShowAsync();
        var pressed = place.Screen.ClickAsync("Gönderildi olarak işaretle");
        await place.WindowAsync();
        var window = await place.WindowsAsync();
        Assert.All(["kilitlenir", "Program e-posta göndermez"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        await place.PressInWindowAsync(sure ? "Gönderildi olarak işaretle" : "Vazgeç");
        await pressed;

        Assert.Equal(sure ? [(nameof(ICrmClient.SendQuoteAsync), Opened)] : [], place.Actions.Select(a => (a.Name, ((QuoteActionRequest)a.Request).RowVersion!)));
        Assert.Equal(sure ? 1 : 0, place.Screen.Buttons("Revize et").Count);
        Assert.Equal(sure ? ["R1 gönderildi olarak işaretlendi."] : [], place.Toasts);
        Assert.False(place.Screen.Button(sure ? "Revize et" : "Kapat").Disabled);
    }

    /// <summary>A revision takes along what is not ordered yet; when that is nothing, the question says so.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Revising_says_when_no_line_is_left_to_take_along(bool left)
    {
        var sent = Sent();
        await using var place = new Place(Everything)
        {
            Stored = sent with { Current = sent.Current with { Lines = [.. sent.Current.Lines.Select((l, i) => l with { OpenQuantity = left && i == 1 ? 1m : 0m })] } },
            Acted = Revised(),
        };
        await place.ShowAsync();
        var pressed = place.Screen.ClickAsync("Revize et");
        await place.WindowAsync();
        var window = await place.WindowsAsync();
        Assert.Equal(left, window.Contains("siparişe dönmemiş kalemleriyle R2 taslağı açılır", StringComparison.Ordinal));
        Assert.Equal(!left, window.Contains("Siparişe dönmemiş kalem kalmadı; R2 taslağı satırsız açılır", StringComparison.Ordinal));
        await place.PressInWindowAsync("Taslağı aç");
        await pressed;
        Assert.Equal(nameof(ICrmClient.ReviseQuoteAsync), Assert.Single(place.Actions).Name);
    }

    /// <summary>The refusal names the line, the quote is read again and the way goes to the draft.</summary>
    [Fact]
    public async Task A_line_that_keeps_the_quote_from_being_sent_is_marked()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Refused("lines[1].netPrice", "Göndermek için net fiyat gerekli."));
        await place.ShowAsync();
        await place.AnswerAsync("Gönderildi olarak işaretle", "Gönderildi olarak işaretle");

        var html = await place.HtmlAsync();
        Assert.Contains("Satır 2: Göndermek için net fiyat gerekli.", html, StringComparison.Ordinal);
        Assert.Contains("<tr class=\"quote-wrong\"", html, StringComparison.Ordinal);
        Assert.Equal(2, place.Calls.Count(c => c == nameof(ICrmClient.GetQuoteAsync)));
        Assert.Equal($"/teklifler/{Id}/duzenle?gonder=true", place.Screen.Button("Düzelt").Href);

        // Somebody saves the draft: the mark was about the lines before.
        place.Stored = place.Stored with { Current = place.Stored.Current with { RowVersion = Newer } };
        await place.SignalAsync(html => !html.Contains("quote-wrong", StringComparison.Ordinal));
        Assert.DoesNotContain("Göndermek için net fiyat gerekli.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>Somebody moved the lines before the quote was read again: the second line is another one by now.</summary>
    [Fact]
    public async Task A_refusal_about_lines_that_changed_since_marks_none()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Refused("lines[1].netPrice", "Göndermek için net fiyat gerekli."));
        await place.ShowAsync();
        place.Stored = place.Stored with { Current = place.Stored.Current with { RowVersion = Newer } };
        await place.AnswerAsync("Gönderildi olarak işaretle", "Gönderildi olarak işaretle");

        var html = await place.HtmlAsync();
        Assert.Contains(Changed, html, StringComparison.Ordinal);
        Assert.All(["quote-wrong", "Satır 2:"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    /// <summary>The refusal is said in words for somebody who looks at the quote, which is read again, and the next press goes with its version.</summary>
    [Theory]
    [InlineData("Gönderildi olarak işaretle", "Gönderildi olarak işaretle")]
    [InlineData("Revize et", "Taslağı aç")]
    [InlineData("Taslağı sil", "Taslağı sil")]
    [InlineData("Yeniden aç", "Yeniden aç")]
    public async Task An_action_on_an_old_page_is_refused_and_goes_again_with_the_newest_version(string button, string yes)
    {
        await using var place = new Place(Everything) { Acted = button switch { "Revize et" => Revised(), _ => Sent() } };
        place.Stored = button switch
        {
            "Gönderildi olarak işaretle" => Quote(), "Revize et" => Sent(), "Taslağı sil" => Revised(), _ => Sent() with { CloseKind = QuoteCloseKind.Closed, Status = QuoteStatus.Closed },
        };
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Changed]));
        await place.ShowAsync();
        place.Stored = place.Stored with { RowVersion = Newer, Current = place.Stored.Current with { Subject = "Yeni konu", RowVersion = Newer } };
        await place.AnswerAsync(button, yes);
        var html = await place.HtmlAsync();
        Assert.All([Changed, "Yeni konu"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Empty(place.Toasts);

        await place.AnswerAsync(button, yes);
        Assert.Equal(Newer, ((QuoteActionRequest)place.Actions[1].Request).RowVersion);
        Assert.Single(place.Toasts);
        Assert.DoesNotContain(Changed, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>What somebody saves while the question is open was not on the screen when the button was pressed.</summary>
    [Fact]
    public async Task The_question_goes_with_the_version_seen_before_it()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Changed]));
        await place.ShowAsync();
        var pressed = place.Screen.ClickAsync("Gönderildi olarak işaretle");
        await place.WindowAsync();
        place.Stored = place.Stored with { RowVersion = Newer, Current = place.Stored.Current with { Subject = "Yeni konu", RowVersion = Newer } };
        await place.SignalAsync(html => html.Contains("Yeni konu", StringComparison.Ordinal));
        await place.PressInWindowAsync("Gönderildi olarak işaretle");
        await pressed;
        Assert.Equal(Opened, ((QuoteActionRequest)Assert.Single(place.Actions).Request).RowVersion);
        Assert.Contains(Changed, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>Two presses before the first drawing: one question or window, and one request.</summary>
    [Theory]
    [InlineData("Gönderildi olarak işaretle", "Gönderildi olarak işaretle")]
    [InlineData("Kapat", "Teklifi kapat")]
    public async Task A_button_pressed_twice_acts_once(string button, string yes)
    {
        var closed = Sent() with { CloseKind = QuoteCloseKind.Lost, Status = QuoteStatus.Lost };
        await using var place = new Place(Everything) { Acted = button == "Kapat" ? closed : Sent() };
        await place.ShowAsync();
        var first = place.Screen.Button(button).OnClick;
        var pressed = new[] { place.Screen.RunAsync(() => first.InvokeAsync(new())), place.Screen.RunAsync(() => first.InvokeAsync(new())) };
        await place.WindowAsync();
        Assert.Single(place.Screen.Parts<MudDialogContainer>());
        var answer = place.Screen.Button(yes, first: false).OnClick;
        var answered = new[] { place.Screen.RunAsync(() => answer.InvokeAsync(new())), place.Screen.RunAsync(() => answer.InvokeAsync(new())) };
        await Task.WhenAll([.. pressed, .. answered]);
        Assert.Single(place.Actions);
        Assert.Single(place.Toasts);
    }

    /// <summary>With 200 lines every box would be slow if all rows were drawn again; the totals still follow, and so does the next edit there.</summary>
    [Fact]
    public async Task An_edit_draws_only_the_rows_of_its_line()
    {
        await using var place = new Place(Everything);
        await place.EditAsync(Id);
        var rows = place.Screen.Parts<QuoteLineRow>();
        var (first, other) = (rows[0], rows.First(r => !ReferenceEquals(r.Line, rows[0].Line)));
        other.Line.Description = "Kimse söylemedi";
        await place.Screen.RunAsync(() => place.Screen.Parts<MudNumericField<decimal?>>().First(b => b.Label == "Miktar").ValueChanged.InvokeAsync(7m));
        Assert.Equal(7m, first.Line.Quantity);
        Assert.DoesNotContain("Kimse söylemedi", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Contains("420,00 USD", await place.HtmlAsync(), StringComparison.Ordinal); // 7 × 60: the alternative follows the quantity of its line
        Assert.True(place.Screen.Parts<UnsavedLock>().Single().Unsaved);

        await place.Screen.RunAsync(() => place.Screen.Parts<MudNumericField<decimal?>>().Last(b => b.Label == "Miktar").ValueChanged.InvokeAsync(9m));
        Assert.Contains("Kimse söylemedi", await place.HtmlAsync(), StringComparison.Ordinal);

        // A refusal after an edit of the last line reaches the first one.
        place.Answers.Enqueue(Refused("lines[0].quantity", "Miktar olmaz."));
        await place.Screen.ClickAsync("Kaydet");
        Assert.Contains("Miktar olmaz.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The server names one line; the editor marks every one and takes the user to the first.</summary>
    [Fact]
    public async Task The_editor_opened_to_send_says_everything_that_is_missing()
    {
        await using var place = new Place(Everything);
        place.Stored = place.Stored with { Current = place.Stored.Current with { ValidUntil = new(2026, 12, 31) } };
        await place.EditAsync(Id, query: "?gonder=true");
        Assert.Contains("Göndermek için düzeltilecek yer: Geçerlilik, Satır 2.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal([false, false, true], place.Screen.Parts<QuoteLineRow>().Select(r => r.FocusPrice));
        Assert.False(place.Screen.Parts<UnsavedLock>().Single().Unsaved);
    }

    [Theory]
    [InlineData("Revize et", "Taslağı aç", nameof(ICrmClient.ReviseQuoteAsync), false)]
    [InlineData("Taslağı sil", "Taslağı sil", nameof(ICrmClient.DiscardQuoteDraftAsync), true)]
    [InlineData("Yeniden aç", "Yeniden aç", nameof(ICrmClient.ReopenQuoteAsync), false)]
    public async Task The_other_actions_go_with_their_version_and_show_the_answered_quote(string button, string yes, string method, bool ofRevision)
    {
        var closed = Sent() with { CloseKind = QuoteCloseKind.Closed, Status = QuoteStatus.Closed };
        await using var place = new Place(Everything) { Acted = button == "Revize et" ? Revised() : Sent() };
        place.Stored = button switch { "Revize et" => Sent(), "Taslağı sil" => Revised(), _ => closed };
        await place.ShowAsync();
        await place.AnswerAsync(button, yes);

        var (name, request) = Assert.Single(place.Actions);
        Assert.Equal((method, ofRevision ? Opened : OfQuote), (name, ((QuoteActionRequest)request).RowVersion));
        Assert.Single(place.Toasts);
        Assert.Equal(button == "Revize et", place.Address.EndsWith($"/teklifler/{Id}/duzenle", StringComparison.Ordinal));
    }

    /// <summary>A repeated request is answered with 200 and the quote as it stands by now (ADR 0030): that is what counts.</summary>
    [Theory]
    [InlineData("revise")]
    [InlineData("reopen")]
    [InlineData("discard")]
    public async Task An_answer_that_shows_another_state_is_no_success(string action)
    {
        var closed = Sent() with { CloseKind = QuoteCloseKind.Lost, Status = QuoteStatus.Lost };
        await using var place = new Place(Everything) { Acted = action switch { "revise" => Sent(), "reopen" => closed, _ => Revised() } };
        place.Stored = action switch { "revise" => Sent(), "reopen" => closed, _ => Revised() };
        await place.ShowAsync();
        var (button, yes) = action switch { "revise" => ("Revize et", "Taslağı aç"), "reopen" => ("Yeniden aç", "Yeniden aç"), _ => ("Taslağı sil", "Taslağı sil") };
        await place.AnswerAsync(button, yes);
        Assert.Empty(place.Toasts);
        Assert.Contains("son hali gösteriliyor", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("/duzenle", place.Address, StringComparison.Ordinal);
    }

    /// <summary>The answer is lost, but the quote that is read again was sent.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_lost_answer_the_quote_itself_says_what_was_done(bool arrived)
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        await place.ShowAsync();
        place.Stored = arrived ? Sent() : place.Stored;
        await place.AnswerAsync("Gönderildi olarak işaretle", "Gönderildi olarak işaretle");
        Assert.Equal(arrived ? 1 : 0, place.Toasts.Count);
        Assert.Equal(!arrived, (await place.HtmlAsync()).Contains("Sunucuya ulaşılamadı.", StringComparison.Ordinal));
        if (!arrived)
        {
            // It did arrive, only later: the quote shows itself as sent, and nothing above it says otherwise.
            place.Stored = Sent() with { RowVersion = Newer };
            await place.SignalAsync(html => html.Contains("Gönderildi olarak işaretlendi", StringComparison.Ordinal));
            Assert.DoesNotContain("Sunucuya ulaşılamadı.", await place.HtmlAsync(), StringComparison.Ordinal);
        }
    }

    /// <summary>The deletion never arrived, and somebody sent the draft: there is none any more, but it was not deleted.</summary>
    [Fact]
    public async Task A_draft_that_was_sent_meanwhile_is_not_called_deleted()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        place.Stored = Revised();
        await place.ShowAsync();
        place.Stored = Revised() is var revised ? revised with
        {
            DraftRevisionNo = null, RowVersion = Newer, Current = revised.Current with { SentAt = Now }, Revisions = [.. revised.Revisions.Select(r => r with { SentAt = Now })],
        } : null!;
        await place.AnswerAsync("Taslağı sil", "Taslağı sil");
        Assert.Empty(place.Toasts);
        Assert.Contains("Sunucuya ulaşılamadı.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_action_answered_after_the_page_was_left_says_nothing()
    {
        await using var place = new Place(Everything) { Acted = Revised() };
        place.Stored = Sent();
        await place.ShowAsync();
        var held = place.Hold(nameof(ICrmClient.ReviseQuoteAsync));
        var acting = place.AnswerAsync("Revize et", "Taslağı aç");
        for (var i = 0; i < 200 && place.Actions.Count == 0; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await place.Screen.LeaveAsync<QuoteDetailPage>();
        held.SetResult();
        await acting;
        Assert.Empty(place.Toasts);
        Assert.DoesNotContain("/duzenle", place.Address, StringComparison.Ordinal);
    }

    /// <summary>What was typed stays through what others save and through a refusal, and goes with the newest version then.</summary>
    [Fact]
    public async Task The_window_that_closes_a_quote_keeps_what_was_typed()
    {
        var closed = Sent() with { CloseKind = QuoteCloseKind.Lost, LossReason = QuoteLossReason.Price, Status = QuoteStatus.Lost };
        await using var place = new Place(Everything) { Acted = closed };
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed([Changed]));
        place.Stored = Sent();
        await place.ShowAsync();
        var closing = place.Screen.ClickAsync("Kapat");
        await place.WindowAsync();
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<QuoteLossReason?>>().Single().ValueChanged.InvokeAsync(QuoteLossReason.Price));
        await place.Screen.TypeAsync("Not (", "Rakip ucuz");
        place.Stored = place.Stored with { RowVersion = Newer, Current = place.Stored.Current with { Subject = "Yeni konu" } };
        await place.SignalAsync(html => html.Contains("Yeni konu", StringComparison.Ordinal));

        await place.Screen.ClickAsync("Teklifi kapat");
        var window = await place.WindowsAsync();
        Assert.Contains("yazdıklarınız duruyor", window, StringComparison.Ordinal);
        Assert.DoesNotContain("yeniden deneyin", window, StringComparison.Ordinal); // the window has read it again itself
        await place.Screen.ClickAsync("Teklifi kapat");
        await closing;

        var sent = place.Actions.Select(a => (CloseQuoteRequest)a.Request).ToList();
        Assert.Equal([OfQuote, Newer], sent.Select(s => s.RowVersion!));
        Assert.All(sent, s => Assert.Equal((QuoteCloseKind.Lost, QuoteLossReason.Price, "Rakip ucuz"), (s.Kind, s.LossReason!.Value, s.Note)));
        Assert.Equal(["TKL-000001 kapatıldı (Kaybedildi)."], place.Toasts);
        Assert.Single(place.Screen.Buttons("Yeniden aç"));
    }

    /// <summary>A refusal that is not about the version offers no second press; that the quote changed too is said, for the next press goes with what was read.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_an_old_version_is_offered_to_be_closed_all_the_same(bool moved)
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Refused("note", "Not uzun."));
        place.Stored = Sent();
        await place.ShowAsync();
        var closing = place.Screen.ClickAsync("Kapat");
        await place.WindowAsync();
        place.Stored = place.Stored with { RowVersion = moved ? Newer : place.Stored.RowVersion };
        await place.Screen.ClickAsync("Teklifi kapat");
        var window = await place.WindowsAsync();
        Assert.Contains("Not uzun.", window, StringComparison.Ordinal);
        Assert.Equal(moved, window.Contains("Teklif bu arada değişti; son hali okundu.", StringComparison.Ordinal));
        Assert.DoesNotContain("Yine de kapatmak", window, StringComparison.Ordinal);
        await place.Screen.ClickAsync("Vazgeç");
        await closing;
    }

    /// <summary>The close arrived and its answer did not; with the note corrected the window says with which note the quote was closed, and by whom.</summary>
    [Fact]
    public async Task A_quote_closed_already_is_said_with_its_note_and_not_closed_again()
    {
        await using var place = new Place(Everything);
        place.Answers.Enqueue(Lost());
        place.Answers.Enqueue(ApiResult<QuoteDetail>.Failed(["Kapatılmış teklifte işlem yapılamaz; önce yeniden açın."]));
        place.Stored = Sent();
        await place.ShowAsync();
        var closing = place.Screen.ClickAsync("Kapat");
        await place.WindowAsync();
        await place.Screen.TypeAsync("Not (", "Rakip ucz");
        await place.Screen.ClickAsync("Teklifi kapat");
        Assert.Contains("Sunucuya ulaşılamadı.", await place.WindowsAsync(), StringComparison.Ordinal);
        place.Stored = place.Stored with { RowVersion = Newer, CloseKind = QuoteCloseKind.Lost, Status = QuoteStatus.Lost, ClosedAt = Now, ClosedByName = "Ayşe Kaya", CloseNote = "Rakip ucz" };
        await place.Screen.TypeAsync("Not (", "Rakip ucuz");
        await place.Screen.ClickAsync("Teklifi kapat");

        var window = await place.WindowsAsync();
        Assert.All(["Teklif zaten kapatılmış", "Kaybedildi", "Ayşe Kaya", "“Rakip ucz”"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.DoesNotContain("önce yeniden açın", window, StringComparison.Ordinal);
        Assert.True(place.Screen.Button("Teklifi kapat").Disabled);
        await place.Screen.ClickAsync("Vazgeç");
        await closing;
        Assert.Single(place.Screen.Buttons("Yeniden aç"));
    }

    /// <summary>
    /// The quote is closed, and a live change was read before or during that. The page reads it once more and that read fails or takes its
    /// time: the close is no less done, and the old buttons cannot be pressed meanwhile.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_close_is_shown_whatever_was_read_beside_it(bool during)
    {
        await using var place = new Place(Everything) { Acted = Sent() with { RowVersion = [9, 9], CloseKind = QuoteCloseKind.Lost, Status = QuoteStatus.Lost } };
        place.Stored = Sent();
        await place.ShowAsync();
        var closing = place.Screen.ClickAsync("Kapat");
        await place.WindowAsync();
        var (answer, sending) = (place.Hold(nameof(ICrmClient.CloseQuoteAsync)), Task.CompletedTask);
        if (during)
        {
            sending = place.Screen.ClickAsync("Teklifi kapat");
        }

        place.Seen = Sent() is var sent ? sent with { Current = sent.Current with { Subject = "Yeni konu" } } : null;
        await place.SignalAsync(html => html.Contains("Yeni konu", StringComparison.Ordinal));
        place.Unreadable = true;
        var reading = place.Hold(nameof(ICrmClient.GetQuoteAsync));
        if (!during)
        {
            sending = place.Screen.ClickAsync("Teklifi kapat");
        }

        answer.SetResult();
        await sending;
        if (during)
        {
            for (var i = 0; i < 200 && place.Screen.Parts<MudDialogContainer>().Count > 0; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.All(place.Screen.Buttons("Kapat"), b => Assert.True(b.Disabled));
        }

        reading.SetResult();
        await closing;
        Assert.Equal(["TKL-000001 kapatıldı (Kaybedildi)."], place.Toasts);
        Assert.Single(place.Screen.Buttons("Yeniden aç"));
        Assert.DoesNotContain("başka biri", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>After a lost answer the same version goes again, so that the server knows the request.</summary>
    [Fact]
    public async Task Closing_without_a_reason_is_repeated_as_it_was()
    {
        await using var place = new Place(Everything) { Acted = Sent() with { CloseKind = QuoteCloseKind.Closed, Status = QuoteStatus.Closed } };
        place.Answers.Enqueue(Lost());
        place.Stored = Sent();
        await place.ShowAsync();
        var closing = place.Screen.ClickAsync("Kapat");
        await place.WindowAsync();
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<QuoteLossReason?>>().Single().ValueChanged.InvokeAsync(QuoteLossReason.Price));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudRadioGroup<QuoteCloseKind>>().Single().ValueChanged.InvokeAsync(QuoteCloseKind.Closed));
        place.Stored = place.Stored with { RowVersion = Newer };
        await place.Screen.ClickAsync("Teklifi kapat");
        await place.Screen.ClickAsync("Teklifi kapat");
        await closing;
        Assert.Equal(2, place.Actions.Count);
        Assert.All(place.Actions, a => Assert.Equal(new CloseQuoteRequest(QuoteCloseKind.Closed, null, null, OfQuote), (CloseQuoteRequest)a.Request with { RowVersion = OfQuote }));
        Assert.All(place.Actions, a => Assert.Equal(OfQuote, ((CloseQuoteRequest)a.Request).RowVersion));
    }

    [Fact]
    public async Task An_old_revision_is_read_and_left_again()
    {
        await using var place = new Place(Everything);
        place.Stored = Revised();
        place.Old = Sent().Current with { Subject = "İlk hali" };
        await place.ShowAsync();
        var chips = place.Screen.Parts<FacetChips<int>>().Single();
        await place.Screen.RunAsync(() => chips.SelectedChanged.InvokeAsync(1));
        var html = await place.HtmlAsync();
        Assert.All(["İlk hali", "Eski revizyon R1 gösteriliyor; son revizyon R2."], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Empty(place.Screen.Buttons("Gönderildi olarak işaretle")); // it would lock what is not on the screen
        Assert.Empty(place.Screen.Buttons("Düzenle"));

        // Somebody deletes the draft: R1 is the last one now.
        place.Stored = Sent();
        await place.SignalAsync(html => !html.Contains("Eski revizyon", StringComparison.Ordinal));
        Assert.Empty(place.Screen.Parts<FacetChips<int>>());
        Assert.DoesNotContain("İlk hali", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The slower answer of the revision chosen first changes nothing, and one that cannot be read leaves the last one on the screen.</summary>
    [Fact]
    public async Task Of_two_old_revisions_the_one_chosen_last_is_shown()
    {
        await using var place = new Place(Everything);
        place.Stored = Revised() is var revised ? revised with
        {
            DraftRevisionNo = 3, Current = revised.Current with { No = 3, Subject = "Son hali" }, Revisions = [.. revised.Revisions, new(3, new(2027, 1, 1), new(2027, 1, 31), null, null)],
        } : null!;
        place.Old = Sent().Current with { Subject = "İlk hali" };
        await place.ShowAsync();
        var slow = place.Hold(nameof(ICrmClient.GetQuoteRevisionAsync));
        var first = ChooseAsync(1);
        place.Old = Sent().Current with { No = 2, Subject = "İkinci hali" };
        await ChooseAsync(2);
        slow.SetResult();
        await first;
        var html = await place.HtmlAsync();
        Assert.Contains("İkinci hali", html, StringComparison.Ordinal);
        Assert.DoesNotContain("İlk hali", html, StringComparison.Ordinal);

        place.Old = null;
        await ChooseAsync(1);
        html = await place.HtmlAsync();
        Assert.All(["R1 okunamadı: Sunucuya ulaşılamadı.", "Son hali"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal(3, place.Screen.Parts<FacetChips<int>>().Single().Selected);

        Task ChooseAsync(int no) => place.Screen.RunAsync(() => place.Screen.Parts<FacetChips<int>>().Single().SelectedChanged.InvokeAsync(no));
    }

    [Fact]
    public async Task The_history_says_which_revision_and_how_it_was_closed_and_the_orders_are_listed()
    {
        await using var place = new Place(CrmPermissions.QuotesView);
        place.Stored = Sent() with
        {
            Events =
            [
                new(QuoteEventKind.Created, Now, "Ayşe", 1, null), new(QuoteEventKind.Sent, Now, "Ayşe", 1, null), new(QuoteEventKind.RevisionDiscarded, Now, "Ayşe", 2, null),
                new(QuoteEventKind.Closed, Now, "Ayşe", 1, "Vazgeçti", QuoteCloseKind.Lost, QuoteLossReason.OutOfStock), new(QuoteEventKind.Reopened, Now, "Ayşe", 1, null),
            ],
            Orders = [new(Guid.NewGuid(), 1, QuoteOrderState.Open, Guid.NewGuid(), "MS-000012", Guid.NewGuid(), null, false, null, Now, null, [])],
        };
        var html = await place.ShowAsync();
        Assert.All(
            ["Oluşturuldu · Ayşe", "R1: Gönderildi · Ayşe", "R2: Revizyon taslağı silindi", "Kaybedildi · neden: Stok yok · Ayşe", "Vazgeçti", "Yeniden açıldı · Ayşe", "MS-000012"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("/siparisler/", html, StringComparison.Ordinal); // may not see the orders
    }

    [Fact]
    public async Task The_quote_follows_what_others_save()
    {
        await using var place = new Place(CrmPermissions.QuotesView);
        await place.ShowAsync();
        place.Stored = place.Stored with { Current = place.Stored.Current with { Subject = "Yeni konu" } };
        await place.SignalAsync(html => html.Contains("Yeni konu", StringComparison.Ordinal));
    }

    private static ApiResult<QuoteDetail> Refused(string field, string message) => ApiResult<QuoteDetail>.Failed(new ApiResult
    {
        Errors = [message], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = [message] },
    });

    private static QuoteDetail Sent() => Quote() is var draft ? draft with
    {
        Status = QuoteStatus.Sent, CanChangeParty = false, Current = draft.Current with { SentAt = Now, SentByName = "Ayşe Kaya" },
        Revisions = [draft.Revisions[0] with { SentAt = Now }],
    } : null!;

    /// <summary>R2 is a draft beside R1, which was sent.</summary>
    private static QuoteDetail Revised() => Sent() is var sent ? sent with
    {
        DraftRevisionNo = 2, Current = Quote().Current with { No = 2 }, Revisions = [.. sent.Revisions, new(2, new(2027, 1, 1), new(2027, 1, 31), null, null)],
    } : null!;

    private static ApiResult<QuoteDetail> Lost() => ApiResult<QuoteDetail>.Failed(new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true });

    private static ProductSummary Card(string code, string name, decimal? price, string? currency) => new(
        Guid.NewGuid(), code, Guid.NewGuid(), null, Brand, name, name, name, Piece, TrackingType.None, null, price, currency, null, true, [], [], [new ProductUnit(Box, 10m)], [], DateTimeOffset.UnixEpoch, null, [1]);

    private static PartySummary Firm(Guid id, string title) => new(id, "C-000007", title, PartyKind.Company, null, null, null, null, null, true, false, true, Now, null, Opened);

    private static QuoteDetail Quote()
    {
        var other = new QuoteLineInfo(Guid.NewGuid(), null, null, "Muadil", null, 2m, Piece, "Adet", null, null, 60m, "USD", 20m, null, null, false, []);
        return new(
            Id, "TKL-000001", Party, "Çelik Rulman", QuoteStatus.Draft, false, null, true, null, null, null, null, null, Now, "Ayşe Kaya",
            new(Id, 1, new(2027, 1, 1), new(2027, 1, 31), Ali.Id, "Ali Veli", null, null, null, null, "Rakip düşük verdi", false, null, null, null, null,
            [
                new(Guid.NewGuid(), Bearing.Id, "RLM-1", "6204 2RS", "SKF", 2m, Piece, "Adet", 3m, 66.67m, 1m, "USD", 20m, null, null, false, [other]),
                new(Guid.NewGuid(), null, null, "Kargo", null, 1m, Piece, "Adet", null, null, null, "TRY", 20m, null, null, false, []),
            ], Opened),
            [new(1, new(2027, 1, 1), new(2027, 1, 31), null, null)], [new(QuoteEventKind.Created, Now, "Ayşe Kaya", 1, null)], OfQuote);
    }

    private sealed class Place : IAsyncDisposable
    {
        private readonly Standing clock = new();
        private HtmlRootComponent page;
        private HtmlRootComponent windows;

        public Place(params string[] permissions) => made = new(() => ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg);
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton<NavigationManager>(new Navigation());
            services.AddSingleton<TimeProvider>(clock);
            if (WindowsFail)
            {
                services.AddSingleton(sp => Breaking.Around(ActivatorUtilities.CreateInstance<DialogService>(sp)));
                services.AddSingleton<Microsoft.AspNetCore.Components.Web.IErrorBoundaryLogger>(new Silent());
            }

            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton(Fake.Of<IPartiesClient>((name, args) => Task.FromResult<object>(ApiResult<PartySummary>.Success(
                name == nameof(IPartiesClient.CreateAsync) ? NewParty! : Firm((Guid)args[0]!, "Çelik Rulman")))));
            services.AddSingleton(Fake.Of<IGeneralRatesClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<GeneralRateInfo>>.Success(Rates))));
            services.AddSingleton(Fake.Of<ISearchClient>((name, args) => name == nameof(ISearchClient.GetProductAsync)
                ? AfterAsync(args[0]!, ApiResult<ProductSummary>.Success(new[] { Other, Priced }.FirstOrDefault(p => p.Id == (Guid)args[0]!) ?? Bearing)) : throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(ICatalogClient.GetUnitsAsync) => ApiResult<IReadOnlyList<UnitSummary>>.Success([new(Piece, "Adet", "ad"), new(Box, "Kutu", "kt")]),
                nameof(ICatalogClient.GetBrandsAsync) => ApiResult<IReadOnlyList<BrandSummary>>.Success([new(Brand, "SKF", true)]),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IEquivalenceClient>((_, _) => Task.FromResult<object>(ApiResult<ProductEquivalents>.Success(
                new("6204", ParseStatus.Parsed, [new(Other.Id, "RLM-2", "6204 ZZ", Brand, "6204 ZZ", true)], [], [])))));
            services.AddSingleton(Fake.Of<Otomasyon.Web.Ui.Inventory.IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<Otomasyon.Web.Ui.Excel.IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ICrmClient>((name, args) =>
            {
                Calls.Add(name);
                return AfterAsync(name, Answer(name, args));
            }));
        }));

        private readonly Lazy<ComponentRenderer> made;

        public ComponentRenderer Screen => made.Value;

        /// <summary>No window can be opened.</summary>
        public bool WindowsFail { get; init; }

        public FakeLiveTransport Live { get; } = new();

        public List<string> Calls { get; } = [];

        public List<SaveQuoteRequest> Created { get; } = [];

        public List<SaveQuoteRequest> Saved { get; } = [];

        public List<(string Name, object Request)> Actions { get; } = [];

        /// <summary>The quote an action answers.</summary>
        public QuoteDetail? Acted { get; init; }

        public QuoteRevisionInfo? Old { get; set; }

        public IReadOnlyList<string> Toasts => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message ?? string.Empty)];

        /// <summary>What the next saves and actions are answered with; then they work.</summary>
        public Queue<ApiResult<QuoteDetail>> Answers { get; } = [];

        public QuoteDetail Stored { get; set; } = Quote();

        /// <summary>The quote cannot be read.</summary>
        public bool Unreadable { get; set; }

        /// <summary>What a read answers when it is not the stored quote: it began before the write beside it.</summary>
        public QuoteDetail? Seen { get; set; }

        /// <summary>What the customer gets on the cards asked for; read when it is asked.</summary>
        public Func<QuoteDiscountsRequest, ApiResult<IReadOnlyList<QuoteCardDiscount>>> Discounts { get; set; } =
            _ => ApiResult<IReadOnlyList<QuoteCardDiscount>>.Success([]);

        /// <summary>The card "Yeni aday" comes back with.</summary>
        public PartySummary? NewParty { get; init; }

        public IReadOnlyList<GeneralRateInfo> Rates { get; init; } = [];

        private readonly Dictionary<object, TaskCompletionSource> held = [];

        /// <summary>The next answer to this method, or about this product, waits until the test lets it go.</summary>
        public TaskCompletionSource Hold(object what) => held[what] = new();

        private async Task<object> AfterAsync(object what, object answer)
        {
            if (held.Remove(what, out var gate))
            {
                await gate.Task;
            }

            return answer;
        }

        public string Address => Screen.Service<NavigationManager>().Uri;

        private object Answer(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(ICrmClient.GetQuoteAsync):
                    return Unreadable ? Lost() : ApiResult<QuoteDetail>.Success(Seen ?? Stored);
                case nameof(ICrmClient.GetQuoteRevisionAsync):
                    return Old is { } old ? ApiResult<QuoteRevisionInfo>.Success(old) : ApiResult<QuoteRevisionInfo>.Failed(["Sunucuya ulaşılamadı."]);
                case nameof(ICrmClient.SendQuoteAsync) or nameof(ICrmClient.ReviseQuoteAsync) or nameof(ICrmClient.DiscardQuoteDraftAsync)
                    or nameof(ICrmClient.CloseQuoteAsync) or nameof(ICrmClient.ReopenQuoteAsync):
                    Actions.Add((name, args[1]!));
                    if (Answers.TryDequeue(out var acted))
                    {
                        return acted;
                    }

                    Stored = Acted!;
                    return ApiResult<QuoteDetail>.Success(Stored);
                case nameof(ICrmClient.GetQuoteDefaultsAsync):
                    return ApiResult<QuoteDefaults>.Success(new(30, 20m, null, null));
                case nameof(ICrmClient.GetContactsAsync):
                    return ApiResult<IReadOnlyList<ContactInfo>>.Success([Ali, .. Calls.Contains(nameof(ICrmClient.CreateContactAsync)) ? [Ece] : Array.Empty<ContactInfo>()]);
                case nameof(ICrmClient.CreateContactAsync):
                    return ApiResult<ContactInfo>.Success(Ece);
                case nameof(ICrmClient.GetQuoteDiscountsAsync):
                    return Discounts((QuoteDiscountsRequest)args[0]!);
                case nameof(ICrmClient.CreateQuoteAsync) or nameof(ICrmClient.SaveQuoteDraftAsync):
                    (name == nameof(ICrmClient.CreateQuoteAsync) ? Created : Saved).Add((SaveQuoteRequest)args[^1]!);
                    return Answers.TryDequeue(out var answer) ? answer : ApiResult<QuoteDetail>.Success(Stored);
                default:
                    throw new NotSupportedException(name);
            }
        }

        /// <summary>Somebody else changed the quote: waits until the page shows it.</summary>
        public async Task SignalAsync(Func<string, bool> shown)
        {
            Live.Send(new LiveSignal(LiveTopic.Quotes, [], [], [], Id));
            for (var i = 0; i < 200 && !shown(await HtmlAsync()); i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.True(shown(await HtmlAsync()));
        }

        /// <summary>The time a read is waited for is over.</summary>
        public Task ElapseAsync() => Screen.RunAsync(() =>
        {
            clock.Elapse();
            return Task.CompletedTask;
        });

        /// <summary>The page itself offers to give up waiting, and no window is open any more.</summary>
        public Task UntilWaitingAsync() => UntilAsync(() => HtmlAsync().GetAwaiter().GetResult().Contains("Vazgeç", StringComparison.Ordinal) && Screen.Parts<MudDialogContainer>().Count == 0);

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 200 && !done(); i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
        }

        /// <summary>Chooses the card in "Alternatif ekle" of the first line.</summary>
        public async Task AddAlternativeAsync(Guid product, Action? meanwhile = null)
        {
            await Screen.RunAsync(() => Screen.Parts<MudMenu>()[^1].OpenMenuAsync(new()));
            await Screen.RunAsync(() => Screen.Parts<MudMenuItem>().First(i => i.Icon == Icons.Material.Filled.CompareArrows).OnClick.InvokeAsync(new()));
            await UntilAsync(() => Screen.Parts<ProductPicker>().Count == 2);
            meanwhile?.Invoke();
            await Screen.RunAsync(() => Screen.Parts<ProductPicker>()[^1].Picked.InvokeAsync(product));
        }

        public async Task EditAsync(Guid? id, Guid? party = null, string? query = null, bool guarded = false)
        {
            await ProvidersAsync();
            await Screen.RunAsync(() =>
            {
                Screen.Service<NavigationManager>().NavigateTo(id is null ? party is null ? "/teklifler/yeni" : $"/teklifler/yeni?cari={party}" : $"/teklifler/{id}/duzenle{query}");
                return Task.CompletedTask;
            });
            page = guarded ? await Screen.ShowAsync<Guarded>([]) : await Screen.ShowAsync<QuoteEditorPage>(new() { [nameof(QuoteEditorPage.Id)] = id });
        }

        public async Task<string> ShowAsync()
        {
            await ProvidersAsync();
            page = await Screen.ShowAsync<QuoteDetailPage>(new() { [nameof(QuoteDetailPage.Id)] = Id });
            return await HtmlAsync();
        }

        private async Task ProvidersAsync()
        {
            await Screen.ShowAsync<MudPopoverProvider>([]);
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
        }

        public Task AddAsync(Guid product) => Screen.RunAsync(() => Screen.Parts<ProductPicker>().Single().Picked.InvokeAsync(product));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(page);

        public Task<string> WindowsAsync() => Screen.HtmlAsync(windows);

        public async Task AnswerAsync(string press, string answer)
        {
            var pressed = Screen.RunAsync(() => Screen.Button(press).OnClick.InvokeAsync(new()));
            await PressInWindowAsync(answer);
            await pressed;
        }

        public async Task PressInWindowAsync(string answer)
        {
            await WindowAsync();
            await Screen.RunAsync(() => Screen.Button(answer, first: false).OnClick.InvokeAsync(new()));
        }

        /// <summary>Waits for the window.</summary>
        public async Task WindowAsync()
        {
            for (var i = 0; i < 200 && Screen.Parts<MudDialogContainer>().Count == 0; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();

        private sealed class Navigation : NavigationManager
        {
            public Navigation() => Initialize("https://localhost/", "https://localhost/");

            protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).AbsoluteUri;

            protected override void SetNavigationLockState(bool value)
            {
            }
        }

        /// <summary>The clock stands; what waits ten seconds waits until the test lets them pass.</summary>
        private sealed class Standing : TimeProvider
        {
            private readonly List<Waiting> waits = [];

            public override DateTimeOffset GetUtcNow() => Now;

            public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                if (dueTime != TimeSpan.FromSeconds(10))
                {
                    return base.CreateTimer(callback, state, dueTime, period);
                }

                var wait = new Waiting(() => callback(state));
                waits.Add(wait);
                return wait;
            }

            public void Elapse() => waits.ToList().ForEach(w => w.Ring());

            private sealed class Waiting(Action ring) : ITimer
            {
                private bool over;

                public void Ring()
                {
                    if (!over)
                    {
                        over = true;
                        ring();
                    }
                }

                public bool Change(TimeSpan dueTime, TimeSpan period) => true;

                public void Dispose() => over = true;

                public ValueTask DisposeAsync()
                {
                    over = true;
                    return ValueTask.CompletedTask;
                }
            }
        }
    }

    /// <summary>A new quote inside what catches a failure of a page, as the layout would.</summary>
    private sealed class Guarded : ComponentBase
    {
        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
        {
            builder.OpenComponent<Microsoft.AspNetCore.Components.Web.ErrorBoundary>(0);
            builder.AddComponentParameter(1, "ChildContent", (RenderFragment)(inner =>
            {
                inner.OpenComponent<QuoteEditorPage>(0);
                inner.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    private sealed class Silent : Microsoft.AspNetCore.Components.Web.IErrorBoundaryLogger
    {
        public ValueTask LogErrorAsync(Exception exception) => ValueTask.CompletedTask;
    }

    /// <summary>A dialog service that opens nothing.</summary>
    public class Breaking : DispatchProxy
    {
        private IDialogService inner = null!;

        public static IDialogService Around(IDialogService inner)
        {
            var proxy = Create<IDialogService, Breaking>();
            ((Breaking)proxy).inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(IDialogService.ShowAsync) ? throw new InvalidOperationException("No window.") : targetMethod.Invoke(inner, args);
    }
}
