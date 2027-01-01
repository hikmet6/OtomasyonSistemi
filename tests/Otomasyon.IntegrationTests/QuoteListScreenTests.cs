using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>Teklifler and the "Teklifler" part of a company card, drawn whole (CRM-08).</summary>
public sealed class QuoteListScreenTests
{
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly DateOnly Day = new(2027, 1, 1);
    private static readonly QuoteListItem Partly = new(
        Guid.NewGuid(), "TK-000007", 1, Day, Day.AddDays(15), Party, "Çelik Rulman", "Bakım", QuoteStatus.PartlyOrdered, true, 2, null, "Ayşe Kaya",
        [new("TRY", 1000m, 1234.5m), new("USD", 10m, 12m)]);

    private static readonly string[] Everything =
        [CrmPermissions.QuotesView, CrmPermissions.QuotesManage, CrmPermissions.QuotesExport, PartiesPermissions.PartiesView];

    [Fact]
    public async Task A_row_says_each_currency_on_its_own_line_and_every_mark()
    {
        await using var place = new Place(Everything);
        var html = await place.ListAsync();

        Assert.All(
            ["TK-000007", "R1", "01.01.2027", "16.01.2027", "Çelik Rulman", "Bakım", "1.234,50 TL", "12,00 USD", "Kısmen siparişe döndü", "Süresi doldu", "R2 taslağı var", "Ayşe Kaya", "Yeni teklif"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Matches("<div class=\"cell-nowrap\">1.234,50 TL</div>\\s*<div class=\"cell-nowrap\">12,00 USD</div>", html);
        Assert.Equal([new QuoteListQuery()], place.Asked);
        Assert.Equal(QuoteListState.Open, place.Asked[0].State);
    }

    [Fact]
    public async Task Without_their_rights_neither_the_button_nor_the_customer_box_is_there()
    {
        await using var place = new Place(CrmPermissions.QuotesView);
        Assert.DoesNotContain("Yeni teklif", await place.ListAsync($"?cari={Party}"), StringComparison.Ordinal);

        Assert.Empty(place.Screen.Parts<PartyPicker>());
        Assert.DoesNotContain("Excel'e aktar", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(Party, place.Asked[0].PartyId);
        Assert.Equal(0, place.Cards);
    }

    [Fact]
    public async Task A_customer_filter_without_its_box_is_said_and_can_be_taken_away()
    {
        await using var place = new Place(CrmPermissions.QuotesView);
        Assert.Contains("Liste bir müşteriye süzülü.", await place.ListAsync($"?durum=tumu&cari={Party}"), StringComparison.Ordinal);

        await place.Screen.ClickAsync("Süzgeci kaldır");

        Assert.Equal(new QuoteListQuery(QuoteListState.All), place.Asked[^1]);
        Assert.EndsWith("/teklifler?durum=tumu", place.Address, StringComparison.Ordinal);
        Assert.DoesNotContain("süzülü", await place.HtmlAsync(), StringComparison.Ordinal);

        await using var whole = new Place(Everything);
        Assert.DoesNotContain("süzülü", await whole.ListAsync($"?cari={Party}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_text_that_finds_nothing_in_one_state_is_offered_in_all_of_them()
    {
        const string Offer = "Tüm durumlarda ara";
        await using var place = new Place(Everything) { Page = query => query.State == QuoteListState.All && query.Text == "TK-000007" ? new([Partly], 1) : new([], 0) };
        Assert.DoesNotContain(Offer, await place.ListAsync(), StringComparison.Ordinal);

        await place.Screen.TypeAsync("Ara", "TK-000007");
        await place.Screen.ClickAsync(Offer);

        Assert.Equal(new QuoteListQuery(QuoteListState.All, "TK-000007"), place.Asked[^1]);
        Assert.Contains("Çelik Rulman", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.TypeAsync("Ara", "yok");
        var html = await place.HtmlAsync();
        Assert.Contains("Bu süzgece uyan teklif yok.", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Offer, html, StringComparison.Ordinal);
    }

    /// <summary>Every filter goes along with the others, and the file is asked for with those of the rows shown.</summary>
    [Fact]
    public async Task The_filters_go_to_the_list_the_address_and_the_file()
    {
        await using var place = new Place(Everything);
        await place.ListAsync();
        await place.Screen.TypeAsync("Ara", "bakım");
        await place.Screen.RunAsync(() => place.Screen.Parts<FacetChips<QuoteListState>>().Single().SelectedChanged.InvokeAsync(QuoteListState.Lost));
        Assert.EndsWith("/teklifler?durum=kaybedildi", place.Address, StringComparison.Ordinal);
        await place.Screen.RunAsync(() => place.Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(
            new PartyListItem(Party, "C-000007", "Çelik Rulman", PartyKind.Company, true, false, true)));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single().ValueChanged.InvokeAsync(Partly.Id));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudDatePicker>()[0].DateChanged.InvokeAsync(new DateTime(2027, 1, 1)));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudDatePicker>()[1].DateChanged.InvokeAsync(new DateTime(2027, 1, 31)));

        Assert.Equal(new QuoteListQuery(QuoteListState.Lost, "bakım", Party, Partly.Id, Day, new DateOnly(2027, 1, 31)), place.Asked[^1]);
        Assert.Equal(7, place.Asked.Distinct().Count());
        Assert.EndsWith($"/teklifler?durum=kaybedildi&cari={Party}", place.Address, StringComparison.Ordinal);
        Assert.Equal(
            $"state=Lost&q=bak%C4%B1m&partyId={Party}&preparedBy={Partly.Id}&from=2027-01-01&to=2027-01-31", place.Screen.Parts<ExcelExportButton>().Single().Query!());
    }

    [Theory]
    [InlineData("", QuoteListState.Open)]
    [InlineData("?durum=yok-boyle", QuoteListState.Open)]
    [InlineData("?durum=suresi-dolan", QuoteListState.Expired)]
    [InlineData("?durum=tumu", QuoteListState.All)]
    public async Task The_address_opens_a_state(string address, QuoteListState state)
    {
        await using var place = new Place(Everything);
        await place.ListAsync(address);

        Assert.Equal(state, Assert.Single(place.Asked).State);
    }

    [Fact]
    public async Task Every_state_has_a_chip_and_an_address_that_leads_back_to_it()
    {
        Assert.Equal(Enum.GetValues<QuoteListState>().Order(), QuoteListScreen.States.Select(s => s.State).Order());
        Assert.All(QuoteListScreen.States, s => Assert.Equal(s.State, QuoteListScreen.FromAddress(s.Name)));

        await using var place = new Place(Everything);
        await place.ListAsync();
        Assert.Equal(QuoteListScreen.States.Select(s => s.State), place.Screen.Parts<FacetChip<QuoteListState>>().Select(c => c.Value));
    }

    [Fact]
    public async Task A_link_with_a_customer_names_them_in_the_box()
    {
        await using var place = new Place(Everything);
        await place.ListAsync($"?durum=tumu&cari={Party}");

        Assert.Equal((QuoteListState.All, Party), (place.Asked[0].State, place.Asked[0].PartyId));
        Assert.Equal("Çelik Rulman", place.Screen.Parts<PartyPicker>().Single().Value?.Title);
    }

    [Fact]
    public async Task The_next_page_comes_under_the_first_and_a_signal_reads_again()
    {
        await using var place = new Place(Everything);
        QuoteListItem[] all = [.. Enumerable.Range(1, QuoteListLimits.PageSize + 1).Select(i => Partly with { Id = Guid.NewGuid(), Code = $"TK-{i:D6}" })];
        place.Page = query => new([.. all.Skip(query.Skip).Take(query.Take)], all.Length);
        await place.ListAsync();
        await place.Screen.RunAsync(() => place.Screen.Parts<MudButton>().Single(b => b.Class?.Contains("search-more", StringComparison.Ordinal) == true).OnClick.InvokeAsync(new()));

        Assert.Equal([0, QuoteListLimits.PageSize], place.Asked.Select(q => q.Skip));
        var html = await place.HtmlAsync();
        Assert.Contains("TK-000051", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Daha fazla göster", html, StringComparison.Ordinal);

        // More than the first page is shown: the list stays and offers to be read again.
        place.Live.Send(new LiveSignal(LiveTopic.Quotes, [], [], [], Guid.NewGuid()));
        await place.UntilAsync(() => place.Screen.Parts<LiveStaleBar>().Single().Visible);
        await place.Screen.RunAsync(() => place.Screen.Parts<LiveStaleBar>().Single().OnRefresh.InvokeAsync());
        Assert.Equal(3, place.Asked.Count);

        place.Live.Send(new LiveSignal(LiveTopic.Quotes, [], [], [], Guid.NewGuid()));
        await place.UntilAsync(() => place.Asked.Count == 4);
    }

    [Fact]
    public async Task The_company_card_counts_the_quotes_and_leads_to_them_and_to_a_new_one()
    {
        await using var place = new Place(Everything);
        var html = await place.CardAsync();

        Assert.Contains("Kısmen siparişe döndü: 2", html, StringComparison.Ordinal);
        Assert.Contains("Tümü: 5", html, StringComparison.Ordinal);
        Assert.Contains($"/teklifler?durum=kismen&cari={Party}", html, StringComparison.Ordinal);
        Assert.Contains($"/teklifler/yeni?cari={Party}", html, StringComparison.Ordinal);

        place.Counts = [];
        place.Live.Send(new LiveSignal(LiveTopic.Quotes, [], [], [], Guid.NewGuid()));
        await place.UntilAsync(() => place.Counted.Count == 2);
        await place.UntilAsync(() => place.HtmlAsync().GetAwaiter().GetResult().Contains("Teklif yok.", StringComparison.Ordinal));
        Assert.All(place.Counted, id => Assert.Equal(Party, id));
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, true, false)] // only a supplier
    [InlineData(true, false, false, false)] // passive
    public async Task A_new_quote_is_offered_only_for_who_may_be_given_one(bool customer, bool candidate, bool active, bool offered)
    {
        await using var place = new Place(Everything) { Company = Card(customer, candidate, active) };

        Assert.Equal(offered, (await place.CardAsync()).Contains("Yeni teklif", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_the_right_to_quotes_the_card_neither_shows_nor_asks_for_them()
    {
        await using var place = new Place(PartiesPermissions.PartiesView);

        Assert.DoesNotContain("Teklif", await place.CardAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Counted);
    }

    private static PartySummary Card(bool customer = true, bool candidate = false, bool active = true) => new(
        Party, "C-000007", "Çelik Rulman", PartyKind.Company, null, null, null, null, null, customer, false, active, DateTimeOffset.UnixEpoch, null, [1], candidate);

    private sealed class Place : IAsyncDisposable
    {
        private HtmlRootComponent page;

        public Place(params string[] permissions) => Screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg);
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton<NavigationManager>(new Navigation());
            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(System.Reflection.DispatchProxy.Create<IFileDownloader, FieldMessageTests.NoCalls>());
            services.AddSingleton(Fake.Of<IPartiesClient>((_, _) =>
            {
                Cards++;
                return Task.FromResult<object>(ApiResult<PartySummary>.Success(Company));
            }));
            services.AddSingleton(Fake.Of<ICrmClient>((name, args) => Task.FromResult(Answer(name, args))));
        });

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        public List<QuoteListQuery> Asked { get; } = [];

        public List<Guid> Counted { get; } = [];

        public int Cards { get; private set; }

        public PartySummary Company { get; init; } = Card();

        public Func<QuoteListQuery, QuoteListPage> Page { get; set; } = _ => new([Partly], 1);

        public IReadOnlyList<QuoteStatusCount> Counts { get; set; } = [new(QuoteStatus.Draft, 3), new(QuoteStatus.PartlyOrdered, 2)];

        public string Address => Screen.Service<NavigationManager>().Uri;

        private object Answer(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(ICrmClient.ListQuotesAsync):
                    Asked.Add((QuoteListQuery)args[0]!);
                    return ApiResult<QuoteListPage>.Success(Page(Asked[^1]));
                case nameof(ICrmClient.CountQuotesAsync):
                    Counted.Add((Guid)args[0]!);
                    return ApiResult<IReadOnlyList<QuoteStatusCount>>.Success(Counts);
                case nameof(ICrmClient.GetQuotePreparersAsync):
                    return ApiResult<IReadOnlyList<QuotePreparer>>.Success([new(Partly.Id, "Ayşe Kaya")]);
                default:
                    throw new NotSupportedException(name);
            }
        }

        public async Task<string> ListAsync(string query = "")
        {
            await Screen.ShowAsync<MudPopoverProvider>([]);
            await Screen.RunAsync(() =>
            {
                Screen.Service<NavigationManager>().NavigateTo("/teklifler" + query);
                return Task.CompletedTask;
            });
            page = await Screen.ShowAsync<QuotesPage>([]);
            return await HtmlAsync();
        }

        public async Task<string> CardAsync()
        {
            page = await Screen.ShowAsync<PartyCardPage>(new() { [nameof(PartyCardPage.Id)] = Party });
            return await HtmlAsync();
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(page);

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 200 && !done(); i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
            await Screen.RunAsync(() => Task.CompletedTask);
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();

        private sealed class Navigation : NavigationManager
        {
            public Navigation() => Initialize("https://localhost/", "https://localhost/");

            protected override void NavigateToCore(string uri, NavigationOptions options)
            {
                Uri = ToAbsoluteUri(uri).AbsoluteUri;
                NotifyLocationChanged(isInterceptedLink: false);
            }
        }
    }
}
