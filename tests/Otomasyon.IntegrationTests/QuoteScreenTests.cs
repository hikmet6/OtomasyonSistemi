using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>The quote editor and the quote, drawn whole (CRM-04).</summary>
public sealed class QuoteScreenTests
{
    private const string Stale = "Teklif siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly Guid Piece = Guid.NewGuid();
    private static readonly Guid Brand = Guid.NewGuid();
    private static readonly byte[] Opened = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly byte[] Newer = [2, 2, 3, 4, 5, 6, 7, 8];
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 11, 30, 0, TimeSpan.Zero);
    private static readonly ContactInfo Ali = new(Guid.NewGuid(), Party, "Ali Veli", "Satın alma", null, null, null, null, true, Opened);
    private static readonly ProductSummary Bearing = Card("RLM-1", "6204 2RS", 100m, "USD");
    private static readonly ProductSummary Other = Card("RLM-2", "6204 ZZ", null, null);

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
        Assert.Empty(place.Screen.Buttons("Teklifi yeniden aç"));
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

        await place.AnswerAsync("Teklifi yeniden aç", "Yeniden aç");
        Assert.DoesNotContain("Benim yazdığım", await place.HtmlAsync(), StringComparison.Ordinal);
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
        Assert.Equal(mine ? 0 : 1, place.Screen.Buttons("Teklifi yeniden aç").Count);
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
        Assert.All(["PDF", "Gönder<", "Revize"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_quote_follows_what_others_save()
    {
        await using var place = new Place(CrmPermissions.QuotesView);
        await place.ShowAsync();
        place.Stored = place.Stored with { Current = place.Stored.Current with { Subject = "Yeni konu" } };
        place.Live.Send(new LiveSignal(LiveTopic.Quotes, [], [], [], Id));

        for (var i = 0; i < 200 && !(await place.HtmlAsync()).Contains("Yeni konu", StringComparison.Ordinal); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Contains("Yeni konu", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    private static ApiResult<QuoteDetail> Lost() => ApiResult<QuoteDetail>.Failed(new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true });

    private static ProductSummary Card(string code, string name, decimal? price, string? currency) => new(
        Guid.NewGuid(), code, Guid.NewGuid(), null, Brand, name, name, name, Piece, TrackingType.None, null, price, currency, null, true, [], [], [], [], DateTimeOffset.UnixEpoch, null, [1]);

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
            [new(1, new(2027, 1, 1), new(2027, 1, 31), null, null)], [new(QuoteEventKind.Created, Now, "Ayşe Kaya", 1, null)], Opened);
    }

    private sealed class Place : IAsyncDisposable
    {
        private HtmlRootComponent page;
        private HtmlRootComponent windows;

        public Place(params string[] permissions) => Screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg);
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton<NavigationManager>(new Navigation());
            services.AddSingleton<TimeProvider>(new Standing());
            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton(Fake.Of<IPartiesClient>((_, args) => Task.FromResult<object>(ApiResult<PartySummary>.Success(
                new((Guid)args[0]!, "C-000007", "Çelik Rulman", PartyKind.Company, null, null, null, null, null, true, false, true, Now, null, Opened)))));
            services.AddSingleton(Fake.Of<ISearchClient>((name, args) => Task.FromResult<object>(name == nameof(ISearchClient.GetProductAsync)
                ? ApiResult<ProductSummary>.Success((Guid)args[0]! == Other.Id ? Other : Bearing) : throw new NotSupportedException(name))));
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(ICatalogClient.GetUnitsAsync) => ApiResult<IReadOnlyList<UnitSummary>>.Success([new(Piece, "Adet", "ad")]),
                nameof(ICatalogClient.GetBrandsAsync) => ApiResult<IReadOnlyList<BrandSummary>>.Success([new(Brand, "SKF", true)]),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IEquivalenceClient>((_, _) => Task.FromResult<object>(ApiResult<ProductEquivalents>.Success(
                new("6204", ParseStatus.Parsed, [new(Other.Id, "RLM-2", "6204 ZZ", Brand, "6204 ZZ", true)], [], [])))));
            services.AddSingleton(Fake.Of<Otomasyon.Web.Ui.Inventory.IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ICrmClient>((name, args) =>
            {
                Calls.Add(name);
                return Task.FromResult(Answer(name, args));
            }));
        });

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        public List<string> Calls { get; } = [];

        public List<SaveQuoteRequest> Created { get; } = [];

        public List<SaveQuoteRequest> Saved { get; } = [];

        /// <summary>What the next saves are answered with; then they work.</summary>
        public Queue<ApiResult<QuoteDetail>> Answers { get; } = [];

        public QuoteDetail Stored { get; set; } = Quote();

        public string Address => Screen.Service<NavigationManager>().Uri;

        private object Answer(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(ICrmClient.GetQuoteAsync):
                    return ApiResult<QuoteDetail>.Success(Stored);
                case nameof(ICrmClient.GetQuoteDefaultsAsync):
                    return ApiResult<QuoteDefaults>.Success(new(30, 20m, null, null));
                case nameof(ICrmClient.GetContactsAsync):
                    return ApiResult<IReadOnlyList<ContactInfo>>.Success([Ali]);
                case nameof(ICrmClient.CreateQuoteAsync) or nameof(ICrmClient.SaveQuoteDraftAsync):
                    (name == nameof(ICrmClient.CreateQuoteAsync) ? Created : Saved).Add((SaveQuoteRequest)args[^1]!);
                    return Answers.TryDequeue(out var answer) ? answer : ApiResult<QuoteDetail>.Success(Stored);
                default:
                    throw new NotSupportedException(name);
            }
        }

        public async Task EditAsync(Guid? id, Guid? party = null)
        {
            await ProvidersAsync();
            await Screen.RunAsync(() =>
            {
                Screen.Service<NavigationManager>().NavigateTo(id is null ? $"/teklifler/yeni?cari={party}" : $"/teklifler/{id}/duzenle");
                return Task.CompletedTask;
            });
            page = await Screen.ShowAsync<QuoteEditorPage>(new() { [nameof(QuoteEditorPage.Id)] = id });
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
            for (var i = 0; i < 200 && Screen.Parts<MudDialogContainer>().Count == 0; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            await Screen.RunAsync(() => Screen.Button(answer, first: false).OnClick.InvokeAsync(new()));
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

        private sealed class Standing : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
