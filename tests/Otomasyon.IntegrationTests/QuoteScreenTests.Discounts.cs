using MudBlazor;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>The discount of the customer in the quote editor (CRM-11).</summary>
public sealed partial class QuoteScreenTests
{
    private const string Apply = "Müşteri iskontosunu uygula";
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
        await place.Screen.TypeAsync("Net fiyat", "60");
        await place.Screen.TypeAsync("Miktar", "1", nth: 0);
        await place.Screen.TypeAsync("Miktar", "1", nth: 1);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Created);
        Assert.Contains("Müşteri iskontosu okunuyor", await place.HtmlAsync(), StringComparison.Ordinal);

        held.SetResult();
        await pressed;
        Assert.Equal([40m, 20m], Percents(place));
        Assert.DoesNotContain("Müşteri iskontosu okunuyor", await place.HtmlAsync(), StringComparison.Ordinal);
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
