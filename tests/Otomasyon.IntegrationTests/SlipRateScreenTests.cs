using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>"Kur gir" and the "Kur yok" mark on the screens: the slip, its window, the list of slips and an open order.</summary>
public sealed class SlipRateScreenTests
{
    private static readonly Guid NoteId = Guid.NewGuid();

    private static DeliveryNoteLine Line(string code, string? currency, decimal? rate = null, bool lacks = false, bool writable = false, int sequence = 0) =>
        new(Guid.NewGuid(), code, "D " + code, code, "SKF", 24, "Adet", null, null)
        {
            UnitPrice = currency is null ? null : 8.33333333m, Currency = currency, Rate = rate, Rates = currency is null or "TRY" ? [] : [new(currency, rate, lacks, rate is not null)], CanWriteRate = writable, CanWritePrice = true, PriceSequence = sequence,
        };

    private static DeliveryNoteDetail Note(params DeliveryNoteLine[] lines) => new(
        new DeliveryNoteItem(NoteId, "TF-000012", Guid.NewGuid(), "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", null, null, Guid.NewGuid(), null, default, "Ayşe", false, lines.Length)
        {
            LacksRate = lines.Any(l => l.LacksRate),
        }, "Depo", null, lines);

    private static ApiResult<DeliveryNoteDetail> Refused(string field, string text) =>
        new() { Errors = [text], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = [text] } };

    private static ComponentRenderer Screen(Func<string, object?[], object> answer, params string[] permissions) =>
        ComponentRenderer.CreateFor([DeliveryNotePermissions.View, InventoryPermissions.PriceView, .. permissions], services =>
            services.AddSingleton(Fake.Of<IDeliveryNotesClient>((name, args) => Task.FromResult(answer(name, args)))));

    private static async Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent> OpenAsync(ComponentRenderer screen, DeliveryNoteDetail note)
    {
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<SlipRatesDialog>("Kur gir", new DialogParameters { [nameof(SlipRatesDialog.Note)] = note }));
        return root;
    }

    [Fact]
    public void A_rate_goes_to_the_lines_without_one_and_to_the_others_only_when_asked()
    {
        var (usd, eur, rated, lira) = (Line("A", "USD", lacks: true, writable: true), Line("B", "EUR", lacks: true, writable: true, sequence: 2),
            Line("C", "USD", 40, writable: true, sequence: 1), Line("D", "TRY"));
        var form = new SlipRateForm(Note(eur, usd, rated, lira));

        Assert.Equal((false, true, null), (form.Replace, form.OffersReplace, form.Request()));
        Assert.Equal(["USD", "EUR"], form.Currencies);
        form["USD"] = 41.5m;
        var request = form.Request()!;
        Assert.Equal([new SlipRate("USD", 41.5m)], request.Rates);
        Assert.Equal([new SlipRateLine(usd.ProductId, "USD", 0)], request.Lines);
        Assert.False(request.Replace);

        (form.Replace, form["EUR"]) = (true, 48);
        Assert.Equal(new HashSet<SlipRateLine> { new(usd.ProductId, "USD", 0), new(eur.ProductId, "EUR", 2), new(rated.ProductId, "USD", 1) }, [.. form.Request()!.Lines!]);

        // Nothing is missing: the window is there to change the rates.
        var full = new SlipRateForm(Note(rated));
        Assert.Equal((true, false), (full.Replace, full.OffersReplace));
        Assert.Empty(full.LeftOut);
    }

    /// <summary>A card sold in two currencies is asked for in each of them, and one that has a rate on some of its lines only when all may change.</summary>
    [Fact]
    public void A_product_gets_the_rate_of_each_currency_it_was_sold_in()
    {
        var both = Line("A", null, writable: true, sequence: 3) with { HasMixedPrices = true, Rates = [new("USD", 40, false, true), new("EUR", null, true, false)] };
        var part = Line("B", "USD", writable: true) with { Rates = [new("USD", null, true, true)] };
        var form = new SlipRateForm(Note(both, part));

        Assert.Equal(["EUR"], form.Currencies);
        Assert.Equal("Farklı fiyatlar (EUR)", Assert.Single(form.Rows).PriceText);
        Assert.Equal(part, Assert.Single(form.LeftOut).Line);
        Assert.False(form.Prefills("USD"));
        form.Replace = true;
        Assert.Equal(["USD", "EUR"], form.Currencies);
        Assert.Empty(form.LeftOut);
        (form["USD"], form["EUR"]) = (41, 48);
        Assert.Equal([new(both.ProductId, "USD", 3), new(both.ProductId, "EUR", 3), new(part.ProductId, "USD", 0)], form.Request()!.Lines!);

        Assert.Equal("USD kur 40", SalePriceScreen.RatesText(both));
        Assert.Equal("kur bir bölümünde yok", SalePriceScreen.RatesText(part));
        Assert.Equal("farklı kurlar", SalePriceScreen.RatesText(part with { Rates = [new("USD", null, false, true)] }));
    }

    /// <summary>A colleague wrote every rate while the window was open (review 09, M-2): it still offers to change them, and keeps what was typed.</summary>
    [Fact]
    public async Task Rates_a_colleague_wrote_meanwhile_can_still_be_changed()
    {
        var line = Line("A", "USD", lacks: true, writable: true);
        var sent = new List<SetSlipRatesRequest>();
        await using var screen = Screen((name, args) =>
        {
            if (name == nameof(IDeliveryNotesClient.GetAsync))
            {
                return ApiResult<DeliveryNoteDetail>.Success(Note(line with { PriceSequence = 1, Rate = 40, Rates = [new("USD", 40, false, true)] }));
            }

            sent.Add((SetSlipRatesRequest)args[1]!);
            return Refused("sequence", "Satış fiyatı bu arada değişti");
        });
        var root = await OpenAsync(screen, Note(line));
        await screen.TypeAsync("Kur (1 USD", "41,5");
        await screen.ClickAsync("Kuru kaydet");

        Assert.Contains("Kurların hepsi yazılmış", await screen.HtmlAsync(root), StringComparison.Ordinal);
        Assert.True(screen.Button("Kuru kaydet").Disabled);
        await screen.RunAsync(() => screen.Parts<MudCheckBox<bool>>().Single(c => c.Label == "Yazılmış kurları da değiştir").ValueChanged.InvokeAsync(true));
        var html = await screen.HtmlAsync(root);
        Assert.All(["value=\"41,5\"", ">40<", "Yazılmış kurları"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        await screen.ClickAsync("Kuru kaydet");

        Assert.Equal((true, new SlipRateLine(line.ProductId, "USD", 1)), (sent[1].Replace, Assert.Single(sent[1].Lines!)));
    }

    /// <summary>A window that is saving stays until its answer is there (review 09, M-1), the one of the sale price too.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_window_that_saves_is_held_until_the_answer(bool rates)
    {
        var answer = new TaskCompletionSource<object>();
        var sale = new SalePriceDetail(Guid.NewGuid(), Guid.NewGuid(), "A", "D A", 1, "Adet", 10, "TRY", null, 0, true, [new SaleWrittenPrice(10, "TRY", null, "Adet", 1)], [],
            [new ProductFormUnit(Guid.NewGuid(), "Adet", 1)]);
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.PriceView], services =>
        {
            services.AddSingleton(Fake.Of<IDeliveryNotesClient>((_, _) => answer.Task));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => name == nameof(IStockOperationsClient.SetSalePriceAsync) ? answer.Task
                : Task.FromResult<object>(ApiResult<SalePriceDetail>.Success(sale))));
        });
        if (rates)
        {
            await screen.ShowAsync<MudDialogProvider>([]);
            await screen.RunAsync(() => SlipRatesDialog.ShowAsync(screen.Service<IDialogService>(), Note(Line("A", "USD", lacks: true, writable: true))) is { IsFaulted: true } broken ? broken : Task.CompletedTask);
            await screen.TypeAsync("Kur (1 USD", "41");
        }
        else
        {
            await screen.ShowAsync<MudDialogProvider>([]);
            await screen.RunAsync(() => SalePriceDialog.ShowAsync(screen.Service<IDialogService>(), sale.MovementId, sale.ProductId, "A") is { IsFaulted: true } broken ? broken : Task.CompletedTask);
            await screen.TypeAsync("Yeni fiyat", "11");
        }

        Assert.Equal((true, null), Closes());
        var saving = screen.ClickAsync(rates ? "Kuru kaydet" : "Fiyatı kaydet");
        Assert.Equal((false, false), Closes());
        answer.SetResult(rates ? Refused("lines[0].productId", "Olmaz") : new ApiResult<SalePriceDetail> { Errors = ["Olmaz"] });
        await saving;
        Assert.Equal((true, null), Closes());

        (bool?, bool?) Closes() => ((IMudDialogInstance)Assert.Single(screen.Parts<MudDialogContainer>())).Options is var options ? (options.CloseOnEscapeKey, options.BackdropClick) : default;
    }

    /// <summary>The answer of the save is the slip as it is now: nothing is read again that could fail (review 09, M-8).</summary>
    [Fact]
    public async Task The_page_shows_the_slip_the_save_answered_with()
    {
        var line = Line("A", "USD", lacks: true, writable: true);
        var reads = 0;
        await using var screen = Screen((name, _) => name switch
        {
            nameof(IDeliveryNotesClient.SetRatesAsync) => ApiResult<DeliveryNoteDetail>.Success(Note(line with { Rate = 41, Rates = [new("USD", 41, false, true)] })),
            _ when reads++ == 0 => ApiResult<DeliveryNoteDetail>.Success(Note(line)),
            _ => ApiResult<DeliveryNoteDetail>.Failed(["okunamadı"]),
        });
        await screen.ShowAsync<MudDialogProvider>([]);
        var page = await screen.ShowAsync<DeliveryNotePage>(new() { [nameof(DeliveryNotePage.Id)] = NoteId });
        var open = screen.ClickAsync("Kur gir");
        await screen.TypeAsync("Kur (1 USD", "41");
        await screen.ClickAsync("Kuru kaydet");
        await open;

        var html = await screen.HtmlAsync(page);
        Assert.Contains("kur 41<", html, StringComparison.Ordinal);
        Assert.All(["okunamadı", DeliveryNoteTexts.NoRate], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task The_history_of_a_price_names_a_rate_written_alone()
    {
        SalePriceChange Rate(int sequence, string? before, decimal? from, decimal? to) => new(sequence, null, "USD", to, null, before, from, null, default, "Ayşe") { RateOnly = true };
        var sale = new SalePriceDetail(Guid.NewGuid(), Guid.NewGuid(), "A", "D A", 60_000, "mm", null, null, null, 3, true,
            [new SaleWrittenPrice(100, "USD", null, "Rulo", 30_000), new SaleWrittenPrice(100, "USD", 40, "Rulo", 30_000), new SaleWrittenPrice(110, "USD", null, "Rulo", 30_000)],
            [Rate(3, "USD", 41.5m, null), Rate(2, "USD", 41, 41.5m), Rate(1, null, null, 41)], [new ProductFormUnit(Guid.NewGuid(), "mm", 1), new ProductFormUnit(Guid.NewGuid(), "Rulo", 30_000)]);
        Assert.Equal(["Kur (USD): 41,5 → yok", "Kur (USD): 41 → 41,5", "Kur (USD): farklı kurlar → 41"], sale.History.Select(SalePriceScreen.RateChangeText));
        var replaced = new SalePriceChange(1, 11, "USD", 42, 10, "USD", null, null, DateTimeOffset.UnixEpoch, null);
        Assert.Equal(("10,00 USD", "10,00 USD · farklı kurlar"), (SalePriceScreen.PreviousText(replaced), SalePriceScreen.PreviousText(replaced with { HadDifferentRates = true })));
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.PriceView], services =>
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<SalePriceDetail>.Success(sale)))));
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<SalePriceDialog>("Pencere",
            new DialogParameters { [nameof(SalePriceDialog.MovementId)] = sale.MovementId, [nameof(SalePriceDialog.ProductId)] = sale.ProductId }));

        var html = await screen.HtmlAsync(root);
        Assert.Contains("Kur (USD): 41 → 41,5", html, StringComparison.Ordinal);
        Assert.Contains("100,00 USD / Rulo, 110,00 USD / Rulo.", html, StringComparison.Ordinal); // still two prices, not three, after the rates
        // With one price at two rates the box holds the price of the roll as it was typed, rate or not.
        Assert.Equal((100m, sale.Units[1].UnitId), SalePriceScreen.Start(sale with { UnitPrice = 0.00333333m, Currency = "USD", Written = [.. sale.Written.Take(2)] }));
    }

    /// <summary>"Kur gir" says only that a price of the products was written; the mark of a closed order's slip goes with it (review 09, M-4).</summary>
    [Fact]
    public async Task A_closed_order_reads_its_slips_again_when_one_of_them_gets_its_rate()
    {
        var product = Guid.NewGuid();
        var (lacks, reads) = (true, 0);
        var branch = Guid.NewGuid();
        var live = new FakeLiveTransport();
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.ReservationsView, InventoryPermissions.PriceView, DeliveryNotePermissions.View], services =>
        {
            services.AddSingleton<ILiveTransport>(live);
            services.AddSingleton(Fake.Of<IOrdersClient>((_, _) =>
            {
                reads++;
                return Task.FromResult<object>(ApiResult<OrderDetail>.Success(Order()));
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BinBranchSummary>>.Failed(["okunamadı"]))));
            services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ITransfersClient>((name, _) => throw new NotSupportedException(name)));
        });
        var page = await screen.ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = NoteId });
        Assert.Contains(DeliveryNoteTexts.NoRate, await screen.HtmlAsync(page), StringComparison.Ordinal);

        Signal(Guid.NewGuid()); // another card's stock
        lacks = false;
        Signal(product);
        for (var i = 0; i < 100 && (await screen.HtmlAsync(page)).Contains(DeliveryNoteTexts.NoRate, StringComparison.Ordinal); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.DoesNotContain(DeliveryNoteTexts.NoRate, await screen.HtmlAsync(page), StringComparison.Ordinal);
        Assert.Equal(2, reads);
        Signal(product); // nothing is missing any more: a closed order does not follow its stock
        await Task.Delay(700, TestContext.Current.CancellationToken);
        Assert.Equal(2, reads);

        void Signal(Guid card) => live.Send(new LiveSignal(LiveTopic.Stock, [card], [], [branch]));

        OrderDetail Order() => new(
            new OrderListItem(NoteId, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, branch, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina",
                DateTimeOffset.UnixEpoch, null, false, IsOpen: false, 1, null) { Version = [7] },
            [new OrderLine(product, "A", "D A", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 5, UnitPrice = 5, Currency = "USD" }])
        {
            DeliveryNotes = [Note(Line("A", "USD", lacks: lacks)).Header],
        };
    }

    [Fact]
    public async Task The_slip_marks_a_price_without_a_rate_and_offers_kur_gir_to_who_may_write()
    {
        var open = await PageAsync(Note(Line("A", "USD", lacks: true, writable: true), Line("B", "EUR", 48.500000m, writable: true)));
        Assert.All([DeliveryNoteTexts.NoRate, "Kur gir", "8,3333 USD / Adet", "kur 48,5<"], text => Assert.Contains(text, open, StringComparison.Ordinal));
        Assert.Equal(2, open.Split(DeliveryNoteTexts.NoRate).Length - 1); // the head and the line

        var onlooker = await PageAsync(Note(Line("A", "USD", lacks: true)));
        Assert.Contains(DeliveryNoteTexts.NoRate, onlooker, StringComparison.Ordinal);
        Assert.DoesNotContain("Kur gir", onlooker, StringComparison.Ordinal);
        var lira = await PageAsync(Note(Line("A", "TRY")));
        Assert.All([DeliveryNoteTexts.NoRate, "Kur gir"], text => Assert.DoesNotContain(text, lira, StringComparison.Ordinal));

        static async Task<string> PageAsync(DeliveryNoteDetail note)
        {
            await using var screen = Screen((_, _) => ApiResult<DeliveryNoteDetail>.Success(note));
            return await screen.HtmlAsync(await screen.ShowAsync<DeliveryNotePage>(new() { [nameof(DeliveryNotePage.Id)] = NoteId }));
        }
    }

    [Fact]
    public async Task The_window_asks_one_rate_a_currency_for_every_foreign_price()
    {
        var sent = new List<SetSlipRatesRequest>();
        var (first, second) = (Line("A", "USD", lacks: true, writable: true), Line("B", "USD", lacks: true, writable: true));
        var note = Note(first, second, Line("C", "EUR", lacks: true, writable: true), Line("D", "USD", lacks: true, writable: true) with { UnitPrice = null, Currency = null, HasMixedPrices = true }, Line("E", "TRY"));
        await using var screen = Screen((_, args) =>
        {
            sent.Add((SetSlipRatesRequest)args[1]!);
            return ApiResult<DeliveryNoteDetail>.Success(note);
        });
        var root = await OpenAsync(screen, note);
        var html = await screen.HtmlAsync(root);

        Assert.Equal(["Kur (1 USD kaç TL)", "Kur (1 EUR kaç TL)"], screen.Parts<NumberBox>().Select(b => b.Label));
        Assert.All(["D A", "D C", "D D", "Farklı fiyatlar (USD)", "data-label=\"Şimdiki kur\""], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.All(["D E", "Yazılmış kurları"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        Assert.All(screen.Parts<MudItem>(), i => Assert.Equal((12, 6), (i.xs, i.sm))); // one under the other on a phone
        Assert.True(screen.Button("Kuru kaydet").Disabled);

        await screen.TypeAsync("Kur (1 USD", "41.125");
        await screen.ClickAsync("Kuru kaydet");

        var request = Assert.Single(sent);
        Assert.Equal([new SlipRate("USD", 41.125m)], request.Rates);
        Assert.Equal([first.ProductId, second.ProductId, note.Lines[3].ProductId], request.Lines!.Select(l => l.ProductId));
        Assert.DoesNotContain("Kuru kaydet", await screen.HtmlAsync(root), StringComparison.Ordinal); // closed
    }

    [Fact]
    public async Task A_text_that_is_no_rate_is_not_sent()
    {
        await using var screen = Screen((name, _) => throw new NotSupportedException(name));
        await OpenAsync(screen, Note(Line("A", "USD", lacks: true, writable: true), Line("B", "EUR", lacks: true, writable: true)));

        await screen.TypeAsync("Kur (1 USD", "41");
        await screen.TypeAsync("Kur (1 EUR", "48x");
        await screen.ClickAsync("Kuru kaydet");

        Assert.False(screen.Button("Kuru kaydet").Disabled);
    }

    [Fact]
    public async Task A_price_changed_meanwhile_is_read_again_and_the_typed_rate_stays()
    {
        var line = Line("A", "USD", lacks: true, writable: true);
        var sent = new List<SetSlipRatesRequest>();
        const string stale = "Satış fiyatı bu arada değişti";
        await using var screen = Screen((name, args) =>
        {
            if (name == nameof(IDeliveryNotesClient.GetAsync))
            {
                return ApiResult<DeliveryNoteDetail>.Success(Note(line with { PriceSequence = 1, UnitPrice = 9 }));
            }

            sent.Add((SetSlipRatesRequest)args[1]!);
            return Refused("sequence", stale);
        });
        var root = await OpenAsync(screen, Note(line));

        await screen.TypeAsync("Kur (1 USD", "41,5");
        await screen.ClickAsync("Kuru kaydet");
        var html = await screen.HtmlAsync(root);
        DialogRefusalTests.AssertBesideTheButtons(stale, html);
        Assert.All(["value=\"41,5\"", "9,00 USD"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        await screen.ClickAsync("Kuru kaydet");

        Assert.Equal([0, 1], sent.Select(r => Assert.Single(r.Lines!).Sequence));
    }

    [Fact]
    public async Task A_refused_rate_stands_under_its_box_and_a_refused_product_is_named()
    {
        var failures = new Queue<(string Field, string Text)>([("rates[1].rate", "Kur geçersiz."), ("lines[0].productId", "Bu olmaz.")]);
        await using var screen = Screen((_, _) =>
        {
            var (field, text) = failures.Dequeue();
            return Refused(field, text);
        });
        var root = await OpenAsync(screen, Note(Line("A", "USD", lacks: true, writable: true), Line("B", "EUR", lacks: true, writable: true)));
        await screen.TypeAsync("Kur (1 USD", "41");
        await screen.TypeAsync("Kur (1 EUR", "48");

        await screen.ClickAsync("Kuru kaydet");
        var html = await screen.HtmlAsync(root);
        Assert.True(html.IndexOf("Kur geçersiz.", StringComparison.Ordinal) > html.IndexOf("Kur (1 EUR", StringComparison.Ordinal), html);
        Assert.DoesNotContain("Kur geçersiz.", html.Split("mud-dialog-actions")[1], StringComparison.Ordinal);
        await screen.ClickAsync("Kuru kaydet");
        DialogRefusalTests.AssertBesideTheButtons("D A: Bu olmaz.", await screen.HtmlAsync(root));
    }

    [Fact]
    public async Task The_list_marks_and_filters_the_slips_without_a_rate_for_who_sees_prices()
    {
        var asked = new List<DeliveryNoteQuery>();
        await using var screen = List(asked, InventoryPermissions.PriceView);
        var root = await screen.ShowAsync<DeliveryNotesPage>([]);
        Assert.Contains(DeliveryNoteTexts.NoRate, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await screen.RunAsync(() => screen.Parts<MudSwitch<bool>>().Single(s => s.Label == "Kuru girilmemiş").ValueChanged.InvokeAsync(true));
        Assert.Equal([false, true], asked.Select(q => q.MissingRate));
        Assert.Equal("missingRate=true", screen.Parts<ExcelExportButton>().Single().Query!());

        await using var warehouse = List([]);
        Assert.DoesNotContain("Kuru girilmemiş", await warehouse.HtmlAsync(await warehouse.ShowAsync<DeliveryNotesPage>([])), StringComparison.Ordinal);

        static ComponentRenderer List(List<DeliveryNoteQuery> asked, params string[] permissions) =>
            ComponentRenderer.CreateFor([DeliveryNotePermissions.View, DeliveryNotePermissions.Export, .. permissions], services =>
            {
                services.AddSingleton(Fake.Of<IDeliveryNotesClient>((_, args) =>
                {
                    asked.Add((DeliveryNoteQuery)args[0]!);
                    return Task.FromResult<object>(ApiResult<DeliveryNoteList>.Success(new DeliveryNoteList(1, [Note(Line("A", "USD", lacks: true)).Header])));
                }));
                services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BinBranchSummary>>.Success([]))));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["yok"]))));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            });
    }

    [Theory]
    [InlineData("USD", null, true, false, true)]
    [InlineData("USD", 41, true, false, false)]
    [InlineData("TRY", null, true, false, false)]
    [InlineData(null, null, true, false, false)]
    [InlineData("USD", null, false, false, false)] // closed: "Fiyat düzenle" is gone and the slips say it
    [InlineData("USD", null, true, true, false)]
    public async Task An_open_order_marks_its_price_without_a_rate(string? currency, int? rate, bool open, bool cancelled, bool marked)
    {
        var order = new OrderDetail(
            new OrderListItem(Guid.NewGuid(), "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Guid.NewGuid(), "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina",
                DateTimeOffset.UnixEpoch, null, false, open, 1, null) { Version = [7], CancelledAt = cancelled ? DateTimeOffset.UnixEpoch : null },
            [new OrderLine(Guid.NewGuid(), "A", "D A", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 5, UnitPrice = currency is null ? null : 5, Currency = currency, Rate = rate }]);
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.ReservationsView, InventoryPermissions.PriceView], services =>
        {
            services.AddSingleton(Fake.Of<IOrdersClient>((_, _) => Task.FromResult<object>(ApiResult<OrderDetail>.Success(order))));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BinBranchSummary>>.Failed(["okunamadı"]))));
            services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ITransfersClient>((name, _) => throw new NotSupportedException(name)));
        });

        var html = await screen.HtmlAsync(await screen.ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = order.Header.Id }));

        Assert.Equal(marked, html.Contains(DeliveryNoteTexts.NoRate, StringComparison.Ordinal));
    }
}
