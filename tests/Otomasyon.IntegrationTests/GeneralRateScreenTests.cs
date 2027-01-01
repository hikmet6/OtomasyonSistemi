using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Rates;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>The general rate on the screens (ADR 0032): suggested under every rate box, put into one only by the user or in the two windows that write the final rate.</summary>
public sealed class GeneralRateScreenTests
{
    /// <summary>12:00 in Istanbul.</summary>
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly GeneralRateInfo Dollar = new("USD", 41.200000m, Now.AddHours(-1));
    private static readonly GeneralRateInfo Euro = new("EUR", 48.5m, Now.AddDays(-1));

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset At { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => At;
    }

    /// <summary>The screen of one kind of window with the general rates it is given, how often they were read, and what it sent.</summary>
    private sealed class Desk : IAsyncDisposable
    {
        public Desk(Task<object>? rates = null)
        {
            Answer = rates ?? Rates(Dollar, Euro);
            Screen = ComponentRenderer.CreateFor(
                [InventoryPermissions.PriceView, InventoryPermissions.PriceChange, InventoryPermissions.ReservationsCreate, InventoryPermissions.CostView, InventoryPermissions.CostChange,
                    InventoryPermissions.StockEntryCreate], services =>
                {
                    services.AddSingleton<TimeProvider>(Time);
                    services.AddSingleton(Fake.Of<IGeneralRatesClient>((_, _) =>
                    {
                        Reads++;
                        return Answer;
                    }));
                    services.AddSingleton(Fake.Of<IStockClient>((_, _) => Task.FromResult<object>(
                        ApiResult<BatchCostDetail>.Success(new(Guid.NewGuid(), Guid.NewGuid(), new(2026, 12, 1), null, 5, "USD", 40, 0, true, [])))));
                    services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult(name switch
                    {
                        nameof(IInventoryClient.GetBinBranchesAsync) => (object)ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Guid.NewGuid(), "DEPO", "Depo", true, 1, 1)]),
                        nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                        nameof(IInventoryClient.GetBinsAsync) => ApiResult<IReadOnlyList<BinInfo>>.Success([]),
                        _ => throw new NotSupportedException(name),
                    })));
                    services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
                    services.AddSingleton(Fake.Of<IReceiptsClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IOrdersClient>((_, args) => Sent(args[1]!, ApiResult<OrderOperationResult>.Failed(["dur"]))));
                    services.AddSingleton(Fake.Of<IDeliveryNotesClient>((_, args) => Sent(args[1]!, ApiResult<DeliveryNoteDetail>.Failed(["dur"]))));
                    services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) =>
                        name == nameof(IStockOperationsClient.GetSalePriceAsync) ? Task.FromResult<object>(ApiResult<SalePriceDetail>.Success(Sale!))
                        : name == nameof(IStockOperationsClient.GetFormAsync) ? Task.FromResult<object>(ApiResult<ProductStockForm>.Failed(["okunamadı"]))
                        : Sent(args[2]!, SaleAnswer)));
                });
        }

        public ComponentRenderer Screen { get; }

        public Clock Time { get; } = new();

        /// <summary>What reading the general rates answers from now on.</summary>
        public Task<object> Answer { get; set; }

        public int Reads { get; private set; }

        public SalePriceDetail? Sale { get; set; }

        public ApiResult<SalePriceDetail> SaleAnswer { get; set; } = ApiResult<SalePriceDetail>.Failed(["dur"]);

        public List<object> Requests { get; } = [];

        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent Root { get; set; }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(Root);

        public async Task OpenAsync<T>(DialogParameters parameters) where T : Microsoft.AspNetCore.Components.IComponent
        {
            Root = await Screen.ShowAsync<MudDialogProvider>([]);
            await Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<T>("Pencere", parameters));
        }

        public Task OpenSaleAsync(SalePriceDetail sale)
        {
            Sale = sale;
            return OpenAsync<SalePriceDialog>(new() { [nameof(SalePriceDialog.MovementId)] = Guid.NewGuid(), [nameof(SalePriceDialog.ProductId)] = sale.ProductId });
        }

        public decimal? Box(string label) => Screen.Parts<NumberBox>().Single(b => b.Label!.StartsWith(label, StringComparison.Ordinal)).GetState(b => b.Value);

        /// <summary>What the first box with this label shows.</summary>
        public string? Text(string label) => Screen.Parts<NumberBox>().First(b => b.Label!.StartsWith(label, StringComparison.Ordinal)).GetState(b => b.Text);

        public Task CurrencyAsync(string currency, int nth = 0) =>
            Screen.RunAsync(() => Screen.Parts<MudSelect<string>>().Where(s => s.Label == "Para birimi").ElementAt(nth).ValueChanged.InvokeAsync(currency));

        private Task<object> Sent(object request, object answer)
        {
            Requests.Add(request);
            return Task.FromResult(answer);
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    private static Task<object> Rates(params GeneralRateInfo[] rates) => Task.FromResult<object>(ApiResult<IReadOnlyList<GeneralRateInfo>>.Success(rates));

    private static OrderDetail Order(params string[] currencies) => new(
        new OrderListItem(Guid.NewGuid(), "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Guid.NewGuid(), "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina",
            Now, null, false, true, currencies.Length, null) { Version = [7] },
        [.. currencies.Select((c, i) => new OrderLine(Guid.NewGuid(), $"K{i}", $"D{i}", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 5, UnitPrice = 10, Currency = c })]);

    private static DeliveryNoteDetail Note(params (string Currency, decimal? Rate)[] lines) => new(
        new DeliveryNoteItem(Guid.NewGuid(), "TF-000012", Guid.NewGuid(), "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", null, null, Guid.NewGuid(), null, Now, "Ayşe", false, lines.Length),
        "Depo", null,
        [.. lines.Select((l, i) => new DeliveryNoteLine(Guid.NewGuid(), $"K{i}", $"D{i}", $"K{i}", "SKF", 24, "Adet", null, null)
        {
            UnitPrice = 10, Currency = l.Currency, Rate = l.Rate, Rates = [new(l.Currency, l.Rate, l.Rate is null, l.Rate is not null)], CanWriteRate = true, CanWritePrice = true,
        })]);

    private static SalePriceDetail Sale(string currency = "USD", decimal? rate = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), "RLM-1", "6205", 24, "Adet", 10, currency, rate, 0, true, [new SaleWrittenPrice(10, currency, rate, "Adet", 24)], [],
        [new ProductFormUnit(Guid.NewGuid(), "Adet", 1)]) { Rates = currency == "TRY" ? [] : [new(currency, [rate])] };

    /// <summary>The same price at several rates: the window has no one rate to show.</summary>
    private static SalePriceDetail MixedRates(params decimal?[] rates) => Sale() with
    {
        Written = [.. rates.Select(r => new SaleWrittenPrice(10, "USD", r, "Adet", 12))], Rates = [new("USD", rates)],
    };

    [Theory]
    [InlineData("2026-12-31T20:59:59Z", "2026-12-31T21:00:00Z", false)] // Istanbul's midnight lies between
    [InlineData("2026-12-31T21:00:00Z", "2027-01-01T20:59:59Z", true)]
    [InlineData("2026-12-31T21:00:00Z", "2027-01-01T21:00:00Z", false)]
    [InlineData("2026-12-31T23:59:59Z", "2027-01-01T00:00:00Z", true)] // another day in UTC alone
    public void The_day_of_a_rate_is_istanbuls(string enteredAt, string now, bool today)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(today, GeneralRateTexts.IsToday(DateTimeOffset.Parse(enteredAt, culture), DateTimeOffset.Parse(now, culture)));
    }

    /// <summary>
    /// A rate box, whatever its label, has the general rate under it (only the page that enters it does not) and its currency changes in the one
    /// place that empties it; and only the two windows that write the final rate may fill a box by themselves.
    /// </summary>
    [Fact]
    public void Every_rate_box_has_the_suggestion_under_it_and_empties_with_its_currency()
    {
        var files = RepoFiles.UiPages().Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .Select(f => (f.Name, f.Text, Boxes: Regex.Matches(f.Text, "<NumberBox .*?/>", RegexOptions.Singleline).Count(box => IsRate(box.Value)))).ToList();
        string[] Names(Func<(string Name, string Text, int Boxes), bool> which) => [.. files.Where(which).Select(f => f.Name).Order(StringComparer.Ordinal)];

        Assert.Equal(9, files.Sum(f => f.Boxes)); // a new one is looked at here
        Assert.Equal(["GeneralRatesPage.razor"], Names(f => f.Boxes != Regex.Count(f.Text, "<RateSuggestion ")));
        Assert.Equal(["SalePriceDialog.razor", "SlipRatesDialog.razor"], Names(f => f.Text.Contains(" Prefills=", StringComparison.Ordinal)));
        Assert.Equal(["GeneralRatesPage.razor", "QuoteEditorPage.razor", "SlipRatesDialog.razor"], Names(f => f.Boxes != Regex.Count(f.Text, "<CurrencySelect "))); // they ask for each currency
        Assert.Equal(["CurrencySelect.razor"], Names(f => Regex.IsMatch(f.Text, "<MudSelect [^\n]*Label=\"Para birimi\"")));

        static bool IsRate(string box) => Regex.IsMatch(box, "Label=\"[^\n]*\\b[Kk]ur(u|\\b)|Value=\"([A-Za-z.]*\\.)?[Rr]ate\"");
    }

    [Fact]
    public async Task An_order_says_the_general_rate_and_saves_it_only_after_kullan()
    {
        await using var desk = new Desk();
        var order = Order("USD", "EUR", "TRY", "USD");
        await desk.OpenAsync<OrderPricesDialog>(new() { [nameof(OrderPricesDialog.Order)] = order });

        var html = await desk.HtmlAsync();
        Assert.Contains("Genel kur: 41,20 (01.01.2027)<", html, StringComparison.Ordinal);
        Assert.Contains("Genel kur: 48,50 (31.12.2026) · bugünün kuru değil", html, StringComparison.Ordinal);
        Assert.Equal(3, desk.Screen.Parts<RateSuggestion>().Count); // none for the lira
        Assert.Equal(1, desk.Reads);
        Assert.True(desk.Screen.Button("Fiyatları kaydet").Disabled); // nothing was put into a box

        await desk.Screen.TypeAsync("Fiyat (1 Adet)", "12");
        await desk.Screen.ClickAsync("Fiyatları kaydet");
        await desk.Screen.ClickAsync("Kullan");
        Assert.Equal("41,2", desk.Text("Kur"));
        await desk.Screen.ClickAsync("Fiyatları kaydet");

        Assert.Equal([null, 41.2m], desk.Requests.Cast<ChangeOrderPricesRequest>().Select(r => Assert.Single(r.Lines!).Rate));
        Assert.Equal(2, desk.Screen.Buttons("Kullan").Count); // it stands in the first box already
    }

    /// <summary>A rate belongs to one currency: it goes with it, whether it came by "Kullan", was typed or could not be read.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("47,9")]
    [InlineData("47x")]
    public async Task Another_currency_empties_the_rate_box(string? typed)
    {
        await using var desk = new Desk();
        await desk.OpenAsync<OrderPricesDialog>(new() { [nameof(OrderPricesDialog.Order)] = Order("USD") });
        await (typed is null ? desk.Screen.ClickAsync("Kullan") : desk.Screen.TypeAsync("Kur", typed));

        await desk.CurrencyAsync("EUR");

        Assert.Null(desk.Box("Kur"));
        await desk.Screen.ClickAsync("Fiyatları kaydet"); // nothing unread is left in the box either
        Assert.Equal(("EUR", null), desk.Requests.Cast<ChangeOrderPricesRequest>().Select(r => (Assert.Single(r.Lines!).Currency, r.Lines![0].Rate)).Single());
    }

    /// <summary>The rate used is not the general one of this moment any more; it still was one for the dollar.</summary>
    [Fact]
    public async Task Another_currency_empties_the_rate_box_after_the_general_rates_moved_on()
    {
        await using var desk = new Desk();
        await desk.OpenAsync<OrderPricesDialog>(new() { [nameof(OrderPricesDialog.Order)] = Order("USD") });
        await desk.Screen.ClickAsync("Kullan");
        (desk.Time.At, desk.Answer) = (Now.AddMinutes(6), Rates(Dollar with { Rate = 41.5m }, Euro));
        await desk.Screen.TypeAsync("Fiyat (1 Adet)", "12"); // draws the box again
        Assert.Contains("Genel kur: 41,50", await desk.HtmlAsync(), StringComparison.Ordinal);

        await desk.CurrencyAsync("EUR");

        Assert.Null(desk.Box("Kur"));
    }

    /// <summary>A rate the record was saved with yesterday is not today's general one, and no rate of another currency either.</summary>
    [Fact]
    public async Task Another_currency_empties_the_written_rate_in_every_kind_of_form()
    {
        var order = Order("USD");
        await ChecksAsync(d => d.OpenAsync<OrderPricesDialog>(new() { [nameof(OrderPricesDialog.Order)] = order with { Lines = [order.Lines[0] with { Rate = 40 }] } }));
        await ChecksAsync(d => d.OpenSaleAsync(Sale(rate: 40)));
        await ChecksAsync(d => d.OpenAsync<BatchCostDialog>(new() { [nameof(BatchCostDialog.BatchId)] = Guid.NewGuid() }));

        var line = new ReceiptLineDetail(Guid.NewGuid(), 1, Guid.NewGuid(), "RLM-1", "6204", "Adet", false, null, null, null, 10, null, null, "v") { UnitPrice = 90, Currency = "USD", Rate = 40 };
        var receipt = new ReceiptDetail(
            Guid.NewGuid(), "MK-000001", Guid.NewGuid(), "DEPO", Guid.NewGuid(), "Tedarikçi", null, new DateOnly(2026, 12, 1), null, ReceiptStatus.AwaitingControl, "Kontrol bekliyor",
            null, null, null, null, null, null, DateTimeOffset.UnixEpoch, null, "v", true, false, ShowsPrice: true, [line], []);
        await ChecksAsync(d => d.OpenAsync<ReceiptLineDialog>(new() { ["Receipt"] = receipt, ["Line"] = line }));

        static async Task ChecksAsync(Func<Desk, Task> open)
        {
            await using var desk = new Desk();
            await open(desk);
            Assert.Equal(40, desk.Box("Kur"));
            await desk.CurrencyAsync("EUR");
            Assert.Null(desk.Box("Kur"));
            await desk.CurrencyAsync("USD");
            Assert.Null(desk.Box("Kur")); // the user chooses again
        }
    }

    [Fact]
    public async Task Another_currency_empties_the_rate_of_a_new_stock_entry()
    {
        await using var desk = new Desk();
        await desk.Screen.ShowAsync<StockEntryPage>([]);
        await desk.CurrencyAsync("USD");
        await desk.Screen.ClickAsync("Kullan");
        Assert.Equal(41.2m, desk.Box("Kur"));

        await desk.CurrencyAsync("EUR");

        Assert.Null(desk.Box("Kur"));
    }

    [Fact]
    public async Task Kullan_in_the_price_of_a_sale_is_the_user_s_choice()
    {
        await using var desk = new Desk();
        await desk.OpenSaleAsync(Sale(rate: 40));
        await desk.Screen.ClickAsync("Kullan");
        desk.SaleAnswer = new() { Errors = ["değişti"], Fields = new Dictionary<string, IReadOnlyList<string>> { ["sequence"] = ["değişti"] } };
        desk.Sale = desk.Sale! with { Rate = 40.5m, Sequence = 1 };

        await desk.Screen.ClickAsync("Fiyatı kaydet");

        Assert.Equal(41.2m, desk.Box("Kur"));
    }

    /// <summary>The same press found the entry of the evening before: nothing was written today, and the page says so.</summary>
    [Fact]
    public async Task A_rate_found_from_an_earlier_day_is_not_taken_for_today_s()
    {
        var (sent, evening) = (new List<EnterGeneralRateRequest>(), Now.AddHours(-15));
        await using var screen = ComponentRenderer.CreateFor([OrganizationPermissions.RatesManage], services =>
        {
            services.AddSingleton<TimeProvider>(new Clock());
            services.AddSingleton(Fake.Of<IGeneralRatesClient>((name, args) =>
            {
                if (name == nameof(IGeneralRatesClient.GetHistoryAsync))
                {
                    return Task.FromResult<object>(ApiResult<GeneralRateHistory>.Success(new GeneralRateHistory([], 0, [])));
                }

                sent.Add((EnterGeneralRateRequest)args[0]!);
                return Task.FromResult<object>(ApiResult<GeneralRateInfo>.Success(new("USD", 41.2m, sent.Count == 1 ? evening : Now)));
            }));
        });
        var root = await screen.ShowAsync<GeneralRatesPage>([]);
        await screen.TypeAsync("Kur (1 USD", "41,2");

        await screen.ClickAsync("Kaydet");
        Assert.Contains("Bu kur 31.12.2026 21:00 tarihinde kaydedilmişti.", await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.ClickAsync("Kaydet"); // the box kept it

        Assert.Equal([41.2m, 41.2m], sent.Select(r => r.Rate!.Value));
        Assert.NotEqual(sent[0].IdempotencyKey, sent[1].IdempotencyKey);
        Assert.DoesNotContain("tarihinde kaydedilmişti", await screen.HtmlAsync(root), StringComparison.Ordinal);
        Assert.True(screen.Button("Kaydet").Disabled);
    }

    [Fact]
    public async Task Without_a_rate_entered_or_read_nothing_is_said()
    {
        foreach (var rates in new[] { Rates(), Task.FromResult<object>(ApiResult<IReadOnlyList<GeneralRateInfo>>.Failed(["okunamadı"])) })
        {
            await using var desk = new Desk(rates);
            await desk.OpenAsync<OrderPricesDialog>(new() { [nameof(OrderPricesDialog.Order)] = Order("USD") });
            var html = await desk.HtmlAsync();
            Assert.All(["Genel kur", "Kullan", "okunamadı"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Kur_gir_opens_with_the_general_rates_and_saves_them_at_one_press()
    {
        await using var desk = new Desk();
        await desk.OpenAsync<SlipRatesDialog>(new() { [nameof(SlipRatesDialog.Note)] = Note(("USD", null), ("EUR", null), ("USD", null)) });

        Assert.Equal((41.2m, 48.5m, 1), (desk.Box("Kur (1 USD"), desk.Box("Kur (1 EUR"), desk.Reads));
        Assert.Equal("41,2", desk.Text("Kur (1 USD"));
        Assert.Contains("bugünün kuru değil", await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.TypeAsync("Kur (1 EUR", "");
        Assert.Null(desk.Box("Kur (1 EUR")); // emptied by the user: it stays empty
        await desk.Screen.ClickAsync("Kuru kaydet");

        Assert.Equal([new SlipRate("USD", 41.2m)], ((SetSlipRatesRequest)Assert.Single(desk.Requests)).Rates);
    }

    [Fact]
    public async Task Rates_already_written_are_not_replaced_by_the_general_one_without_the_user()
    {
        await using var desk = new Desk();
        await desk.OpenAsync<SlipRatesDialog>(new() { [nameof(SlipRatesDialog.Note)] = Note(("USD", 40)) });

        Assert.Null(desk.Box("Kur (1 USD"));
        Assert.True(desk.Screen.Button("Kuru kaydet").Disabled);
        await desk.Screen.ClickAsync("Kullan");
        Assert.Equal(41.2m, desk.Box("Kur (1 USD"));
    }

    [Theory]
    [InlineData("40,5")]
    [InlineData("40x")]
    public async Task Rates_that_arrive_late_leave_what_is_being_typed(string typed)
    {
        foreach (var slip in new[] { true, false })
        {
            var late = new TaskCompletionSource<object>();
            await using var desk = new Desk(late.Task);
            await (slip ? desk.OpenAsync<SlipRatesDialog>(new() { [nameof(SlipRatesDialog.Note)] = Note(("USD", null)) }) : desk.OpenSaleAsync(Sale()));
            await desk.Screen.KeyAsync("Kur", typed); // still in the box

            await desk.Screen.RunAsync(async () =>
            {
                late.SetResult(await Rates(Dollar));
                await Task.Yield();
            });

            Assert.Contains("Genel kur: 41,20", await desk.HtmlAsync(), StringComparison.Ordinal);
            Assert.Contains($"value=\"{typed}\"", await desk.HtmlAsync(), StringComparison.Ordinal);
            Assert.Equal(typed == "40,5" ? 40.5m : null, desk.Box("Kur"));
        }
    }

    [Fact]
    public async Task The_price_of_a_written_sale_opens_with_the_general_rate_where_it_has_none()
    {
        await using var desk = new Desk();
        await desk.OpenSaleAsync(Sale());
        Assert.Equal(41.2m, desk.Box("Kur"));

        await desk.CurrencyAsync("EUR");
        Assert.Equal(48.5m, desk.Box("Kur"));
        await desk.CurrencyAsync("USD");
        await desk.Screen.ClickAsync("Fiyatı kaydet");
        Assert.Equal((10m, "USD", 41.2m), desk.Requests.Cast<SetSalePriceRequest>().Select(r => (r.UnitPrice, r.Currency, r.Rate)).Single());

        await desk.Screen.TypeAsync("Kur", "");
        await desk.CurrencyAsync("EUR");
        Assert.Null(desk.Box("Kur")); // the user emptied it: a price without a rate stays possible

        await using var written = new Desk();
        await written.OpenSaleAsync(Sale(rate: 40));
        Assert.Equal(40, written.Box("Kur"));
        Assert.True(written.Screen.Button("Fiyatı kaydet").Disabled);
    }

    /// <summary>Rates that stand are not written over by the general one, and a new price waits for the rate the user names (review 09 fix, I-1).</summary>
    [Fact]
    public async Task A_sale_at_one_price_and_several_rates_says_them_and_takes_no_rate_by_itself()
    {
        foreach (var (sale, text) in new[]
        {
            (MixedRates(40, 41), "Satırların kuru farklı: 40, 41."),
            (MixedRates(40, null), "Satırların kuru farklı: 40, bir bölümünde yok."),
        })
        {
            await using var desk = new Desk();
            await desk.OpenSaleAsync(sale);
            Assert.Null(desk.Box("Kur"));
            Assert.Contains(text, await desk.HtmlAsync(), StringComparison.Ordinal);
            Assert.True(desk.Screen.Button("Fiyatı kaydet").Disabled);

            await desk.Screen.TypeAsync("Yeni fiyat", "11");
            await desk.Screen.ClickAsync("Fiyatı kaydet");
            Assert.Empty(desk.Requests);
            Assert.Contains("Yazılmış kurlar silinmesin diye kaydedilmedi; kuru yazın.", await desk.HtmlAsync(), StringComparison.Ordinal);

            await desk.Screen.ClickAsync("Kullan");
            await desk.Screen.ClickAsync("Fiyatı kaydet");
            Assert.Equal((11m, 41.2m), desk.Requests.Cast<SetSalePriceRequest>().Select(r => (r.UnitPrice, r.Rate)).Single());
        }
    }

    /// <summary>The currency chosen away and back emptied the box, not the user: the written rate is not taken out by that.</summary>
    [Fact]
    public async Task A_written_rate_is_only_taken_out_by_the_user()
    {
        await using var desk = new Desk();
        await desk.OpenSaleAsync(Sale(rate: 40));
        await desk.CurrencyAsync("EUR");
        await desk.CurrencyAsync("USD");
        Assert.Contains("Yazılmış kur: 40", await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync("Fiyatı kaydet");
        Assert.Empty(desk.Requests);

        await desk.Screen.TypeAsync("Kur", "41"); // what was typed went with its currency, and so did that it was typed
        await desk.CurrencyAsync("EUR");
        await desk.CurrencyAsync("USD");
        await desk.Screen.ClickAsync("Fiyatı kaydet");
        Assert.Empty(desk.Requests);

        await desk.CurrencyAsync("EUR"); // the box of EUR emptied says nothing of the rate written in USD
        await desk.Screen.TypeAsync("Kur", "5");
        await desk.Screen.TypeAsync("Kur", "");
        await desk.CurrencyAsync("USD");
        await desk.Screen.ClickAsync("Fiyatı kaydet");
        Assert.Empty(desk.Requests);

        await desk.Screen.TypeAsync("Kur", "5");
        await desk.Screen.TypeAsync("Kur", "");
        await desk.Screen.ClickAsync("Fiyatı kaydet");
        Assert.Null(((SetSalePriceRequest)Assert.Single(desk.Requests)).Rate);
    }

    [Fact]
    public async Task A_rate_written_meanwhile_takes_the_place_of_the_general_one_nobody_touched()
    {
        await using var desk = new Desk();
        await desk.OpenSaleAsync(Sale());
        desk.SaleAnswer = new() { Errors = ["değişti"], Fields = new Dictionary<string, IReadOnlyList<string>> { ["sequence"] = ["değişti"] } };
        desk.Sale = desk.Sale! with { Rate = 40, Rates = [new("USD", [40])], Sequence = 1 };

        await desk.Screen.ClickAsync("Fiyatı kaydet");

        Assert.Equal(40, desk.Box("Kur"));
    }

    [Fact]
    public async Task The_rates_are_read_again_only_after_a_while()
    {
        var (clock, reads) = (new ManualTimeProvider(), 0);
        var reader = new GeneralRateReader(Fake.Of<IGeneralRatesClient>((_, _) =>
        {
            reads++;
            return reads == 2 ? Task.FromResult<object>(ApiResult<IReadOnlyList<GeneralRateInfo>>.Failed(["yok"])) : Rates(Dollar);
        }), clock);

        await Task.WhenAll(reader.ReadAsync(), reader.ReadAsync());
        clock.Advance(TimeSpan.FromMinutes(4));
        await reader.ReadAsync();
        Assert.Equal(1, reads);

        clock.Advance(TimeSpan.FromMinutes(1));
        await reader.ReadAsync();
        Assert.Equal((2, Dollar), (reads, reader.Find("USD"))); // the failed one leaves what is known
    }

    [Fact]
    public async Task The_screen_enters_one_rate_at_a_time_and_a_lost_answer_keeps_its_key()
    {
        var (sent, entered) = (new List<EnterGeneralRateRequest>(), new List<GeneralRateEntry> { new("EUR", 48.5m, Euro.EnteredAt, "Ayşe Yılmaz") });
        await using var screen = ComponentRenderer.CreateFor([OrganizationPermissions.RatesManage], services =>
        {
            services.AddSingleton<TimeProvider>(new Clock());
            services.AddSingleton(Fake.Of<IGeneralRatesClient>((name, args) =>
            {
                if (name == nameof(IGeneralRatesClient.GetHistoryAsync))
                {
                    return Task.FromResult<object>(ApiResult<GeneralRateHistory>.Success(new GeneralRateHistory([.. entered], entered.Count, [.. entered])));
                }

                sent.Add((EnterGeneralRateRequest)args[0]!);
                if (sent.Count == 1)
                {
                    return Task.FromResult<object>(new ApiResult<GeneralRateInfo> { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true });
                }

                entered.Insert(0, new("USD", sent[^1].Rate!.Value, Now, "Ayşe Yılmaz"));
                return Task.FromResult<object>(ApiResult<GeneralRateInfo>.Success(Dollar));
            }));
        });
        var root = await screen.ShowAsync<GeneralRatesPage>([]);
        var html = await screen.HtmlAsync(root);
        Assert.All(["Henüz girilmedi.", "48,50", "31.12.2026 12:00 · Ayşe Yılmaz", "bugünün kuru değil"], text => Assert.Contains(text, html, StringComparison.Ordinal));

        await screen.TypeAsync("Kur (1 EUR", "x"); // the other box stops nothing here
        await screen.TypeAsync("Kur (1 USD", "41.2");
        await screen.ClickAsync("Kaydet");
        Assert.Contains("Sunucuya ulaşılamadı.", await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.ClickAsync("Kaydet");

        Assert.Equal([("USD", 41.2m), ("USD", 41.2m)], sent.Select(r => (r.Currency!, r.Rate!.Value)));
        Assert.Equal(sent[0].IdempotencyKey, sent[1].IdempotencyKey);
        html = await screen.HtmlAsync(root);
        Assert.Contains("41,20", html, StringComparison.Ordinal);
        Assert.All(["Sunucuya ulaşılamadı.", "Henüz girilmedi."], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        Assert.True(screen.Button("Kaydet").Disabled); // the box is empty again
    }
}
