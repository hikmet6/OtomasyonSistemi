using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Rates;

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
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>The screen of one kind of window with the general rates it is given, how often they were read, and what it sent.</summary>
    private sealed class Desk : IAsyncDisposable
    {
        public Desk(Task<object>? rates = null)
        {
            Screen = ComponentRenderer.CreateFor(
                [InventoryPermissions.PriceView, InventoryPermissions.PriceChange, InventoryPermissions.ReservationsCreate, OrganizationPermissions.RatesManage], services =>
                {
                    services.AddSingleton<TimeProvider>(new Clock());
                    services.AddSingleton(Fake.Of<IGeneralRatesClient>((_, _) =>
                    {
                        Reads++;
                        return rates ?? Rates(Dollar, Euro);
                    }));
                    services.AddSingleton(Fake.Of<IOrdersClient>((_, args) => Sent(args[1]!, ApiResult<OrderOperationResult>.Failed(["dur"]))));
                    services.AddSingleton(Fake.Of<IDeliveryNotesClient>((_, args) => Sent(args[1]!, ApiResult<DeliveryNoteDetail>.Failed(["dur"]))));
                    services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) =>
                        name == nameof(IStockOperationsClient.GetSalePriceAsync) ? Task.FromResult<object>(ApiResult<SalePriceDetail>.Success(Sale!)) : Sent(args[2]!, SaleAnswer)));
                });
        }

        public ComponentRenderer Screen { get; }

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
        [new ProductFormUnit(Guid.NewGuid(), "Adet", 1)]);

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

    /// <summary>A new box for the rate of a price suggests the general one too; only the page that enters it does not.</summary>
    [Fact]
    public void Every_rate_box_has_the_suggestion_under_it()
    {
        var boxes = RepoFiles.UiPages().Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .Where(f => new[] { " Label=\"Kur\"", " Label=\"Kur (", " Label=\"@($\"Kur (" }.Any(label => f.Text.Contains(label, StringComparison.Ordinal))).ToList();

        Assert.True(boxes.Count >= 7, string.Join(", ", boxes.Select(b => b.Name)));
        Assert.Equal(["GeneralRatesPage.razor"], boxes.Where(b => !b.Text.Contains("<RateSuggestion ", StringComparison.Ordinal)).Select(b => b.Name));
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
        await desk.Screen.ClickAsync("Fiyatları kaydet");

        Assert.Equal([null, 41.2m], desk.Requests.Cast<ChangeOrderPricesRequest>().Select(r => Assert.Single(r.Lines!).Rate));
        Assert.Equal(2, desk.Screen.Buttons("Kullan").Count); // it stands in the first box already
    }

    [Fact]
    public async Task The_general_rate_of_one_currency_does_not_stay_for_another_and_a_typed_one_does()
    {
        await using var desk = new Desk();
        await desk.OpenAsync<OrderPricesDialog>(new() { [nameof(OrderPricesDialog.Order)] = Order("USD") });

        await desk.Screen.ClickAsync("Kullan");
        await desk.CurrencyAsync("EUR");
        Assert.Null(desk.Box("Kur"));

        await desk.Screen.TypeAsync("Kur", "47,9");
        await desk.CurrencyAsync("USD");
        Assert.Equal(47.9m, desk.Box("Kur"));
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

    [Fact]
    public async Task A_rate_written_meanwhile_takes_the_place_of_the_general_one_nobody_touched()
    {
        await using var desk = new Desk();
        await desk.OpenSaleAsync(Sale());
        desk.SaleAnswer = new() { Errors = ["değişti"], Fields = new Dictionary<string, IReadOnlyList<string>> { ["sequence"] = ["değişti"] } };
        desk.Sale = desk.Sale! with { Rate = 40, Sequence = 1 };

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
