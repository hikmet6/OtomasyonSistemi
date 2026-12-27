using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Daha fazla göster" of Ürün Ara (review 08 platform M3): it offers only what the server can page, and a page that
/// fails leaves the button for another try. Pure; no database.
/// </summary>
public sealed class SearchLayerViewTests
{
    private static SearchCard Card(int number) => new(
        Guid.NewGuid(), $"RLM-{number:000000}", "6206", "6206", Guid.NewGuid(), "SKF", Guid.NewGuid(), "Sabit Bilyalı", "6206", "Adet",
        true, ParseStatus.Parsed, [], null, SearchMatch.Key, false, false, null, null, null);

    private static SearchLayerView View(int shown, int total, int kept) =>
        new(new SearchLayerResult(SearchLayer.SameBaseWithQuery, total, total > kept, [.. Enumerable.Range(0, shown).Select(Card)], kept));

    private static ApiResult<SearchResponse> Page(IReadOnlyList<SearchCard> cards) => ApiResult<SearchResponse>.Success(new SearchResponse(
        "6206", SearchKind.Designation, null, [new SearchGroup(null, [new SearchLayerResult(SearchLayer.SameBaseWithQuery, 2142, true, cards, 1000)])],
        [], [], [], true, 1));

    [Fact]
    public void A_cut_layer_offers_more_only_up_to_what_the_server_keeps()
    {
        var cut = View(shown: 1000, total: 2142, kept: 1000);
        var open = View(shown: 30, total: 2142, kept: 1000);

        Assert.False(cut.HasMore);
        Assert.True(open.HasMore);
        Assert.Equal("30 / 1000+", open.Count);
        Assert.Equal("30 / 45", View(shown: 30, total: 45, kept: 45).Count);
    }

    [Fact]
    public void A_layer_the_user_opened_further_or_is_opening_counts_as_touched()
    {
        // A live read replaces only untouched layers; the others get the Yenile bar (review 17 platform I-3).
        var view = View(shown: 2, total: 2142, kept: 1000);
        Assert.False(view.Touched);

        view.Loading = true;
        Assert.True(view.Touched);
        view.Loading = false;
        view.Take(ApiResult<SearchResponse>.Failed(["Sunucuya ulaşılamadı."]));
        Assert.False(view.Touched);

        Assert.Null(view.Take(Page([Card(8)])));
        Assert.True(view.Touched);
    }

    [Fact]
    public void A_page_that_fails_keeps_the_button_and_says_why()
    {
        var view = View(shown: 30, total: 2142, kept: 1000);

        var error = view.Take(ApiResult<SearchResponse>.Failed(["Sunucuya ulaşılamadı."]));

        Assert.Equal("Sunucuya ulaşılamadı.", error);
        Assert.True(view.HasMore);
        Assert.Equal(30, view.Cards.Count);
    }

    [Fact]
    public void A_page_adds_the_cards_not_shown_yet_and_an_empty_page_ends_the_layer()
    {
        var view = View(shown: 2, total: 2142, kept: 1000);
        var again = view.Cards[1];

        Assert.Null(view.Take(Page([again, Card(7)])));
        Assert.Equal(3, view.Cards.Count);

        Assert.Null(view.Take(Page([])));
        Assert.False(view.HasMore);
    }

    [Fact]
    public void A_page_of_cards_shown_already_still_moves_the_next_page_on()
    {
        // Review 08 fix round R8: a stock change reorders the layer and a page brings back only cards shown already; the
        // next "more" asks past it instead of for the same page again.
        var view = View(shown: 3, total: 2142, kept: 1000);
        Assert.Equal(3, view.Skip);

        Assert.Null(view.Take(Page([view.Cards[0], view.Cards[2]])));

        Assert.Equal(3, view.Cards.Count);
        Assert.Equal(5, view.Skip);
        Assert.True(view.HasMore);
    }

    [Fact]
    public void A_live_signal_concerns_the_search_when_it_names_a_card_shown_the_exact_match_included()
    {
        // T2-03 polish round, P-2: an internal code (RSB-000007) answers with "Kesin eşleşme" alone, no layer at all.
        var exact = Card(7);
        var view = View(shown: 2, total: 2, kept: 2);
        var answer = Page([]).Value! with { Resolved = new SearchResolved(SearchMatch.InternalCode, [exact]), Groups = [] };
        static LiveSignal Stock(Guid product) => new(LiveTopic.Stock, [product], [], []);

        Assert.True(SearchLive.Concerns(Stock(exact.Id), answer, []));
        Assert.True(SearchLive.Concerns(Stock(exact.Id), answer, [view]));
        Assert.True(SearchLive.Concerns(Stock(view.Cards[1].Id), answer, [view]));
        Assert.True(SearchLive.Concerns(Stock(view.Cards[1].Id), answer with { Resolved = null }, [view]));
        Assert.False(SearchLive.Concerns(Stock(Guid.NewGuid()), answer, [view]));
        Assert.False(SearchLive.Concerns(LiveSignal.Everything(LiveTopic.Stock), null, []));
    }
}
