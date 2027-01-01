using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// From one sale to the next on Hızlı İşlem and Stok Çıkış (T2-04, P-1 to P-3, P-8): whatever way the user goes (product,
/// shelf, customer, tab, location, save, refusal), nothing of the previous sale goes out with the next one. The pages are
/// drawn whole; their clients answer from here.
/// </summary>
public sealed class SaleScreenTests
{
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Condition = Guid.NewGuid();
    private static readonly BinInfo ShelfA = new(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo ShelfB = ShelfA with { Id = Guid.NewGuid(), Code = "AA02" };
    private static readonly BinContentRow First = Row("6204-ZZ", ShelfA);
    private static readonly BinContentRow Second = Row("6205", ShelfA);
    private static readonly BinContentRow OnB = Row("6206", ShelfB);
    private static readonly PartyListItem Ayse = Customer("Ayşe Makina");
    private static readonly PartyListItem Berk = Customer("Berk Rulman");
    private static readonly string[] seller =
        [InventoryPermissions.StockExitSell, InventoryPermissions.StockExitWaste, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceView, DeliveryNotePermissions.View];

    private static BinContentRow Row(string code, BinInfo bin) =>
        new(Guid.NewGuid(), "RLM-" + code, code, bin.Id, Guid.NewGuid(), new DateOnly(2026, 11, 2), Condition, 9, DocumentRef.None);

    private static PartyListItem Customer(string title) => new(Guid.NewGuid(), "C-" + title[..1], title, PartyKind.Company, true, false, true);

    /// <summary>Every quick action by name: one that is added is missing here and is never posted as another.</summary>
    [Fact]
    public void Every_quick_action_has_its_own_operation_and_permission() =>
        Assert.Equal(
            [
                (QuickOperationPage.QuickAction.Sale, StockOperationKind.Sale, InventoryPermissions.StockExitSell),
                (QuickOperationPage.QuickAction.Waste, StockOperationKind.Waste, InventoryPermissions.StockExitWaste),
                (QuickOperationPage.QuickAction.InternalUse, StockOperationKind.InternalUse, InventoryPermissions.StockExitInternalUse),
                (QuickOperationPage.QuickAction.Damage, StockOperationKind.Damage, InventoryPermissions.DamagedMark),
                (QuickOperationPage.QuickAction.Move, StockOperationKind.Move, InventoryPermissions.StockMoveMove),
                (QuickOperationPage.QuickAction.Reserve, (StockOperationKind?)null, InventoryPermissions.ReservationsCreate),
            ],
            Enum.GetValues<QuickOperationPage.QuickAction>().Select(a => (a, QuickOperationPage.KindOf(a), QuickOperationPage.PermissionOf(a))));

    /// <summary>The same for the tabs of Stok Çıkış.</summary>
    [Fact]
    public void Every_tab_of_the_exit_page_has_its_own_operation_and_permission() =>
        Assert.Equal(
            [
                (StockExitPage.ExitTab.Sale, StockOperationKind.Sale, InventoryPermissions.StockExitSell),
                (StockExitPage.ExitTab.Reserve, (StockOperationKind?)null, InventoryPermissions.ReservationsCreate),
                (StockExitPage.ExitTab.Waste, StockOperationKind.Waste, InventoryPermissions.StockExitWaste),
                (StockExitPage.ExitTab.InternalUse, StockOperationKind.InternalUse, InventoryPermissions.StockExitInternalUse),
            ],
            Enum.GetValues<StockExitPage.ExitTab>().Select(t => (t, StockExitPage.KindOf(t), StockExitPage.PermissionOf(t))));

    [Fact]
    public async Task A_quick_sale_that_was_written_leaves_nothing_for_the_next_one()
    {
        await using var desk = await DeskAsync<QuickOperationPage>();
        await desk.ScanAsync("AA01");
        await desk.SellAsync(First, Ayse, price: 120, currency: "EUR", rate: 48, receiver: "Mehmet Usta");
        await desk.Screen.ClickAsync("Sat · kaydet");
        await desk.ChooseAsync(Second);
        await desk.Screen.ClickAsync("Sat");

        Assert.Null(desk.Screen.Parts<PartyPicker>().Single().Value);
        Assert.Equal((null, "TRY", null), desk.Price());
        await desk.QuantityAsync(1);
        await desk.Screen.ClickAsync("Sat · kaydet");
        var next = desk.Sent[1];
        Assert.Equal((null, null, Second.ProductId, (decimal?)null), (next.PartyId, next.ReceivedBy, next.Lines[0].ProductId, next.Lines[0].UnitPrice));
        Assert.NotEqual(desk.Sent[0].IdempotencyKey, next.IdempotencyKey);
    }

    /// <summary>T2-06, A-1: a price box tells its page only when it is left, by the click on "Sat · kaydet" itself; that click sells nothing.</summary>
    [Fact]
    public async Task A_sale_is_not_written_without_the_price_nobody_could_read_and_the_next_product_starts_empty()
    {
        await using var desk = await DeskAsync<QuickOperationPage>();
        await desk.ScanAsync("AA01");
        await desk.SellAsync(First, Ayse, price: 120);
        await desk.Screen.TypeAsync("Fiyat", "120 lira");
        await desk.Screen.ClickAsync("Sat · kaydet");
        Assert.Empty(desk.Sent);
        Assert.Contains(TypedNumber.NotANumberMessage, await desk.HtmlAsync(), StringComparison.Ordinal);

        await desk.ChooseAsync(Second);
        await desk.QuantityAsync(1);
        await desk.Screen.ClickAsync("Sat · kaydet");
        Assert.Null(Assert.Single(desk.Sent).Lines[0].UnitPrice);
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_product_of_the_shelf_takes_neither_the_price_nor_the_receiver_of_the_first()
    {
        await using var desk = await DeskAsync<QuickOperationPage>();
        await desk.ScanAsync("AA01");
        await desk.SellAsync(First, Ayse, price: 120, receiver: "Mehmet Usta");

        await desk.ChooseAsync(Second); // tapped over the first; the action stands
        await desk.QuantityAsync(1);
        await desk.Screen.ClickAsync("Sat · kaydet");

        var sent = Assert.Single(desk.Sent);
        Assert.Equal((Second.ProductId, (decimal?)null, (string?)null), (sent.Lines[0].ProductId, sent.Lines[0].UnitPrice, sent.ReceivedBy));
    }

    [Fact]
    public async Task A_searched_product_drops_the_receiver_and_the_refusal_of_the_one_before()
    {
        await using var desk = await DeskAsync<QuickOperationPage>();
        await desk.ScanAsync("AA01");
        await desk.SearchAsync(First);
        await desk.QuantityAsync(1);
        await desk.Screen.ClickAsync("Sat");
        await desk.ReceiverAsync("Mehmet Usta");
        desk.Refusal = "Bu ürün satılamaz.";
        await desk.Screen.ClickAsync("Sat · kaydet");
        Assert.Contains("Bu ürün satılamaz.", await desk.HtmlAsync(), StringComparison.Ordinal);

        await desk.SearchAsync(Second);

        Assert.DoesNotContain("Bu ürün satılamaz.", await desk.HtmlAsync(), StringComparison.Ordinal);
        desk.Refusal = null;
        await desk.QuantityAsync(1);
        await desk.Screen.ClickAsync("Sat · kaydet");
        Assert.Null(desk.Sent[^1].ReceivedBy);
    }

    [Fact]
    public async Task Another_shelf_never_takes_the_batch_chosen_on_the_one_before()
    {
        await using var desk = await DeskAsync<QuickOperationPage>();
        await desk.ScanAsync("AA01");
        await desk.SellAsync(First, Ayse, price: 120);

        await desk.ScanAsync("AA01"); // the same shelf read again: the line stays
        Assert.Equal(2m, desk.Screen.Parts<QuantityField>().Single().Quantity);

        await desk.ScanAsync("AA02");
        Assert.Empty(desk.Screen.Parts<QuantityField>());

        await desk.ChooseAsync(OnB);
        await desk.QuantityAsync(1);
        await desk.Screen.ClickAsync("Sat");
        await desk.Screen.ClickAsync("Sat · kaydet");
        var line = Assert.Single(desk.Sent).Lines[0];
        Assert.Equal((ShelfB.Id, OnB.BatchId, OnB.ProductId, (decimal?)null), (line.FromBinId, line.FromBatchId, line.ProductId, line.UnitPrice));
    }

    [Fact]
    public async Task A_shelf_that_is_not_read_leaves_no_form_of_the_one_before()
    {
        await using var desk = await DeskAsync<QuickOperationPage>();
        await desk.ScanAsync("AA01");
        await desk.SellAsync(First, Ayse, price: 120);

        await desk.ScanAsync("B:BASKA:AA01");

        Assert.Empty(desk.Screen.Parts<QuantityField>());
        Assert.DoesNotContain("6204-ZZ", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_location_starts_hizli_islem_over()
    {
        await using var desk = await DeskAsync<QuickOperationPage>();
        await desk.ScanAsync("AA01");
        await desk.SellAsync(First, Ayse, price: 120);
        await desk.Screen.ClickAsync("Sat · kaydet");
        await desk.ChooseAsync(Second);

        await desk.Screen.RunAsync(() => desk.Screen.Parts<OperationLocationSelect>().Single().OnChanged.InvokeAsync());

        Assert.Empty(desk.Screen.Parts<QuantityField>());
        var html = await desk.HtmlAsync();
        Assert.All(["Kaydedildi:", "6205"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_price_and_the_receiver_belong_to_the_customer(bool quick)
    {
        await using var desk = quick ? await DeskAsync<QuickOperationPage>() : await DeskAsync<StockExitPage>();
        await StartAsync(desk, quick);
        await desk.PriceAsync(120, "EUR", 48);
        await desk.ReceiverAsync("Mehmet Usta");

        await desk.CustomerAsync(Ayse); // the first customer chosen: what was typed is theirs
        Assert.Equal((120m, "EUR", 48m), desk.Price());

        await desk.CustomerAsync(Berk);
        Assert.Equal((null, "TRY", null), desk.Price());
        await desk.Screen.ClickAsync(quick ? "Sat · kaydet" : "Kaydet");
        var sent = Assert.Single(desk.Sent);
        Assert.Equal((Berk.Id, (string?)null, (decimal?)null), (sent.PartyId, sent.ReceivedBy, sent.Lines[0].UnitPrice));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_sale_keeps_what_was_typed_and_its_key_and_shows_no_older_success(bool quick)
    {
        await using var desk = quick ? await DeskAsync<QuickOperationPage>() : await DeskAsync<StockExitPage>();
        await StartAsync(desk, quick);
        var save = quick ? "Sat · kaydet" : "Kaydet";
        if (quick)
        {
            await desk.CustomerAsync(Berk);
            await desk.Screen.ClickAsync(save);
            Assert.Contains("Kaydedildi:", await desk.HtmlAsync(), StringComparison.Ordinal);
            await StartAsync(desk, quick, scan: false);
        }

        await desk.CustomerAsync(Ayse);
        await desk.PriceAsync(120, "EUR", 48);
        await desk.ReceiverAsync("Mehmet Usta");
        desk.Refusal = "Sunucuya ulaşılamadı.";
        await desk.Screen.ClickAsync(save);
        var html = await desk.HtmlAsync();
        Assert.Contains("Sunucuya ulaşılamadı.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Kaydedildi:", html, StringComparison.Ordinal);
        Assert.Equal((120m, "EUR", 48m), desk.Price());

        desk.Refusal = null;
        await desk.Screen.ClickAsync(save);
        Assert.Equal(desk.Sent[^2].IdempotencyKey, desk.Sent[^1].IdempotencyKey);
        Assert.Equal((Ayse.Id, "Mehmet Usta", 120m), (desk.Sent[^1].PartyId, desk.Sent[^1].ReceivedBy, desk.Sent[^1].Lines[0].UnitPrice));
    }

    /// <summary>A sale takes from its own location; the goods of another one are neither shown nor counted (P-23).</summary>
    [Fact]
    public async Task Stok_cikis_suggests_no_shelf_of_another_location()
    {
        await using var desk = await DeskAsync<StockExitPage>();
        desk.Suggestions =
        [
            new(ShelfA.Id, "AA01", Branch, Guid.NewGuid(), Condition, default, 1.5m, 1.5m),
            new(Guid.NewGuid(), "ZZ99", Guid.NewGuid(), Guid.NewGuid(), Condition, default, 0.5m, 7),
        ];
        await StartAsync(desk, quick: false);

        var html = await desk.HtmlAsync();
        Assert.Contains("AA01", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ZZ99", html, StringComparison.Ordinal);
        Assert.Contains("Önerilen raflarda 1,5 Adet var; 2 istendi.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_written_sale_does_not_come_back_with_its_tab()
    {
        await using var desk = await DeskAsync<StockExitPage>();
        await StartAsync(desk, quick: false);
        await desk.CustomerAsync(Ayse);
        await desk.PriceAsync(120, "TRY", null);
        await desk.ReceiverAsync("Mehmet Usta");
        await desk.Screen.ClickAsync("Kaydet");

        await desk.TabAsync(1);
        await desk.TabAsync(0);

        Assert.Null(desk.Screen.Parts<PartyPicker>().Single().Value);
        Assert.Null(desk.Screen.Parts<ProductPicker>().Single().Value);
        Assert.Equal((null, "TRY", null), desk.Price());
        Assert.Null(desk.Screen.Parts<QuantityField>().Single().Quantity);
        Assert.DoesNotContain("Mehmet Usta", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sale_not_written_yet_goes_along_to_another_tab()
    {
        await using var desk = await DeskAsync<StockExitPage>();
        await StartAsync(desk, quick: false);
        await desk.CustomerAsync(Ayse);
        await desk.PriceAsync(120, "TRY", null);

        await desk.TabAsync(1);
        await desk.TabAsync(0);

        Assert.Equal((Ayse, 120m), (desk.Screen.Parts<PartyPicker>().Single().Value, desk.Price().Price));
    }

    [Fact]
    public async Task On_stok_cikis_another_product_drops_the_price_of_the_one_before()
    {
        await using var desk = await DeskAsync<StockExitPage>();
        await StartAsync(desk, quick: false);
        await desk.PriceAsync(120, "EUR", 48);

        await desk.SearchAsync(Second);

        Assert.Equal((null, "TRY", null), desk.Price());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_sale_screens_name_the_unit_of_the_price(bool quick)
    {
        await using var desk = quick ? await DeskAsync<QuickOperationPage>() : await DeskAsync<StockExitPage>();
        await StartAsync(desk, quick);

        Assert.Contains("1 Adet)", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_sale_takes_its_price_the_same_way_on_both_screens_and_never_from_who_may_not_see_prices(bool quick)
    {
        var save = quick ? "Sat · kaydet" : "Kaydet";
        await using var desk = quick ? await DeskAsync<QuickOperationPage>() : await DeskAsync<StockExitPage>();
        await StartAsync(desk, quick);
        await desk.CustomerAsync(Ayse);
        await desk.PriceAsync(120, "EUR", 48);
        await desk.Screen.ClickAsync(save);
        var priced = Assert.Single(desk.Sent).Lines[0];
        Assert.Equal((First.ProductId, 2m, (decimal?)120m, "EUR", (decimal?)48m), (priced.ProductId, priced.Quantity, priced.UnitPrice, priced.Currency, priced.Rate));

        string[] unpriced = [.. seller.Where(p => p != InventoryPermissions.PriceView)];
        await using var blind = quick ? await DeskAsync<QuickOperationPage>(unpriced) : await DeskAsync<StockExitPage>(unpriced);
        await StartAsync(blind, quick);
        await blind.CustomerAsync(Ayse);
        Assert.Empty(blind.Screen.Parts<LinePriceFields>());
        await blind.Screen.ClickAsync(save);
        var plain = Assert.Single(blind.Sent).Lines[0];
        Assert.Equal((2m, null, null, null), (plain.Quantity, plain.UnitPrice, plain.Currency, plain.Rate));
    }

    /// <summary>A product and a quantity on the sale form, no customer yet.</summary>
    private static async Task StartAsync(Desk desk, bool quick, bool scan = true)
    {
        if (quick)
        {
            if (scan)
            {
                await desk.ScanAsync("AA01");
            }

            await desk.ChooseAsync(First);
            await desk.QuantityAsync(2);
            await desk.Screen.ClickAsync("Sat");
        }
        else
        {
            await desk.SearchAsync(First);
            await desk.QuantityAsync(2);
        }
    }

    private static async Task<Desk> DeskAsync<TPage>(string[]? permissions = null) where TPage : Microsoft.AspNetCore.Components.IComponent
    {
        var desk = new Desk(permissions ?? seller);
        await desk.OpenAsync<TPage>();
        return desk;
    }

    /// <summary>One sale screen with the shop behind it: a location with two shelves, three products and two customers.</summary>
    private sealed class Desk : IAsyncDisposable
    {
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root;

        public Desk(string[] permissions) => Screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddSingleton(Fake.Of<IInventoryClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(IInventoryClient.GetBinBranchesAsync) => Of<IReadOnlyList<BinBranchSummary>>([new(Branch, "DEPO", "Merkez Depo", true, 2, 2)]),
                nameof(IInventoryClient.GetStorageConditionsAsync) => Of<IReadOnlyList<StorageConditionInfo>>([new(Condition, "Kutulu", 1, true, false, true)]),
                nameof(IInventoryClient.GetBinsAsync) => Of<IReadOnlyList<BinInfo>>([ShelfA, ShelfB, ShelfA with { Id = Guid.NewGuid(), Kind = BinKind.Reserved, Code = "AYRILANLAR" }]),
                nameof(IInventoryClient.ResolveBinAsync) => Of(((string)args[0]!).EndsWith("AA02", StringComparison.Ordinal) ? ShelfB : ShelfA),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IStockClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(IStockClient.GetBinContentsAsync) => (Guid)args[0]! == ShelfB.Id
                    ? Of(new BinContents(ShelfB, 1, [OnB]))
                    : Of(new BinContents(ShelfA, 2, [First, Second])),
                nameof(IStockClient.GetProductStockAsync) => ApiResult<ProductStockDetail>.Failed(["okunamadı"]),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(IStockOperationsClient.GetFormAsync) => Of(Form((Guid)args[0]!)),
                nameof(IStockOperationsClient.GetReasonsAsync) => Of<IReadOnlyList<StockReasonInfo>>([]),
                nameof(IStockOperationsClient.SuggestAsync) => Of(Suggestions),
                nameof(IStockOperationsClient.GetLastSalePriceAsync) => Of(new LastSalePriceResult(null)),
                nameof(IStockOperationsClient.PostAsync) => Post((StockOperationRequest)args[1]!),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(
                Of(new CurrentDeviceResponse(Guid.NewGuid(), "El terminali", default, Branch)))));
            services.AddSingleton(Fake.Of<IOrdersClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
        });

        public ComponentRenderer Screen { get; }

        /// <summary>The sales sent to the server, written or refused.</summary>
        public List<StockOperationRequest> Sent { get; } = [];

        /// <summary>Where the smart pick would take a line from.</summary>
        public IReadOnlyList<PickSuggestionInfo> Suggestions { get; set; } = [];

        /// <summary>What the server answers a sale with; null writes it.</summary>
        public string? Refusal { get; set; }

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        private static ProductStockForm Form(Guid id)
        {
            var row = new[] { First, Second, OnB }.Single(r => r.ProductId == id);
            return new ProductStockForm(id, row.InternalCode, row.Designation, true, Guid.NewGuid(), "Adet", false, [], false, false);
        }

        private object Post(StockOperationRequest request)
        {
            Sent.Add(request);
            return Refusal is { } refusal ? ApiResult<StockOperationResult>.Failed([refusal]) : Of(new StockOperationResult(Guid.NewGuid(), false, []));
        }

        public async Task OpenAsync<TPage>() where TPage : Microsoft.AspNetCore.Components.IComponent => root = await Screen.ShowAsync<TPage>([]);

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task ScanAsync(string text) => Screen.RunAsync(() => Screen.Parts<Otomasyon.Web.Ui.Scanning.ScanButton>()[0].OnRead.InvokeAsync(text));

        /// <summary>Taps a row of the shelf.</summary>
        public Task ChooseAsync(BinContentRow row) => Screen.TapAsync(row.InternalCode);

        /// <summary>Picks a product in the search box, over the one chosen (its cross) if there is one.</summary>
        public async Task SearchAsync(BinContentRow row)
        {
            if (Screen.Parts<ProductPicker>().Single().Value is not null)
            {
                await Screen.RunAsync(() => Screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(null));
            }

            await Screen.RunAsync(() => Screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(Form(row.ProductId)));
        }

        public Task QuantityAsync(decimal quantity) => Screen.RunAsync(() => Screen.Parts<QuantityField>().Single().QuantityChanged.InvokeAsync(quantity));

        public Task CustomerAsync(PartyListItem? customer) => Screen.RunAsync(() => Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(customer));

        public Task ReceiverAsync(string name) => Screen.TypeAsync("Teslim alan", name);

        public Task TabAsync(int index) => Screen.RunAsync(() => Screen.Parts<MudTabs>().Single().ActivePanelIndexChanged.InvokeAsync(index));

        public (decimal? Price, string Currency, decimal? Rate) Price()
        {
            var line = Screen.Parts<LinePriceFields>().Single().Line;
            return (line.UnitPrice, line.Currency, line.Rate);
        }

        /// <summary>Types the price in its boxes, as the user does.</summary>
        public async Task PriceAsync(decimal price, string currency, decimal? rate)
        {
            await Screen.TypeAsync("Fiyat", price.ToString(OperationTexts.Turkish));
            await Screen.RunAsync(() => Screen.Parts<MudSelect<string>>().Single(s => s.Label == "Para birimi").ValueChanged.InvokeAsync(currency));
            if (rate is { } known)
            {
                await Screen.TypeAsync("Kur", known.ToString(OperationTexts.Turkish));
            }
        }

        public async Task SellAsync(BinContentRow row, PartyListItem customer, decimal price, string currency = "TRY", decimal? rate = null, string? receiver = null)
        {
            await ChooseAsync(row);
            await QuantityAsync(2);
            await Screen.ClickAsync("Sat");
            await CustomerAsync(customer);
            await PriceAsync(price, currency, rate);
            if (receiver is not null)
            {
                await ReceiverAsync(receiver);
            }
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
