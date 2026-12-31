using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Deliveries;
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
            UnitPrice = currency is null ? null : 8.33333333m, Currency = currency, Rate = rate, LacksRate = lacks, CanWriteRate = writable, CanWritePrice = true, PriceSequence = sequence,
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
        Assert.Equal([new SlipRateLine(usd.ProductId, 0)], request.Lines);
        Assert.False(request.Replace);

        (form.Replace, form["EUR"]) = (true, 48);
        Assert.Equal(new HashSet<SlipRateLine> { new(usd.ProductId, 0), new(eur.ProductId, 2), new(rated.ProductId, 1) }, [.. form.Request()!.Lines!]);

        // Nothing is missing: the window is there to change the rates.
        var full = new SlipRateForm(Note(rated));
        Assert.Equal((true, false), (full.Replace, full.OffersReplace));
        Assert.Empty(full.LeftOut);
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
    public async Task The_window_asks_one_rate_a_currency_and_says_what_it_leaves_out()
    {
        var sent = new List<SetSlipRatesRequest>();
        var (first, second) = (Line("A", "USD", lacks: true, writable: true), Line("B", "USD", lacks: true, writable: true));
        var note = Note(first, second, Line("C", "EUR", lacks: true, writable: true), Line("D", "USD", lacks: true) with { UnitPrice = null, Currency = null, HasMixedPrices = true }, Line("E", "TRY"));
        await using var screen = Screen((_, args) =>
        {
            sent.Add((SetSlipRatesRequest)args[1]!);
            return ApiResult<DeliveryNoteDetail>.Success(note);
        });
        var root = await OpenAsync(screen, note);
        var html = await screen.HtmlAsync(root);

        Assert.Equal(["Kur (1 USD kaç TL)", "Kur (1 EUR kaç TL)"], screen.Parts<NumberBox>().Select(b => b.Label));
        Assert.All(["D A", "D C", "D D", "farklı fiyatlarla", "data-label=\"Şimdiki kur\""], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.All(["D E", "Yazılmış kurları"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        Assert.All(screen.Parts<MudItem>(), i => Assert.Equal((12, 6), (i.xs, i.sm))); // one under the other on a phone
        Assert.True(screen.Button("Kuru kaydet").Disabled);

        await screen.TypeAsync("Kur (1 USD", "41.125");
        await screen.ClickAsync("Kuru kaydet");

        var request = Assert.Single(sent);
        Assert.Equal([new SlipRate("USD", 41.125m)], request.Rates);
        Assert.Equal([first.ProductId, second.ProductId], request.Lines!.Select(l => l.ProductId));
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
