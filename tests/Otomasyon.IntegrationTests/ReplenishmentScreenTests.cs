#pragma warning disable BL0006 // The render tree is the only way to see what a closed select offers.
using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>The screens of T2-07 as they are used; the pages are drawn whole and their clients answer from here.</summary>
public sealed class ReplenishmentScreenTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Store = Guid.NewGuid();

    private static readonly MinMaxRow Few = new(
        Store, "MAĞAZA", Guid.NewGuid(), "RLM-000001", "6205 ZZ", "SKF", "Adet", true, 4, 1.5m, 3, 8.5m, 10, 20, 1.5m);

    private static readonly ReplenishmentItem Bearing = new(Guid.NewGuid(), "RLM-000001", "6205 ZZ", "SKF", "Adet", false, 4, 6, 5, 10, 30, 40, 15);
    private static readonly ReplenishmentItem Grease = new(Guid.NewGuid(), "GRS-000001", "LGMT 2", "SKF", "Kg", true, 1, 0, 0, 5, null, 12.5m, 4);
    private static readonly ReplenishmentItem Belt = new(Guid.NewGuid(), "KYS-000001", "SPA 1250", "Optibelt", "Adet", false, 0, 0, 0, 7, null, 9, 7);

    [Fact]
    public async Task The_report_shows_both_kinds_with_their_counts_and_sends_its_filters()
    {
        await using var shop = new Shop
        {
            Levels = query => query.Kind == MinMaxKind.Below
                ? new(2, [Few], 2, 7)
                : new(1, [Few with { InternalCode = "RLM-000009", IsActive = false, OnHand = 26, Difference = 6, Min = null }], 2, 1),
        };
        await shop.ShowAsync<MinMaxPage>();
        var html = await shop.HtmlAsync();

        Assert.All(["Min Altı / Maks Üstü", "Min altı (2)", "Maks üstü (7)", "MAĞAZA", "RLM-000001", "6205 ZZ", "SKF", "8,5", ">1,5</b> Adet", "Daha fazla göster (1 / 2)"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("Pasif", html, StringComparison.Ordinal);
        Assert.Contains(shop.Screen.Parts<MudSelectItem<Guid?>>(), item => item.Value is null); // every location at once

        await shop.ChooseAsync("Lokasyon", Store);
        await shop.Screen.TypeAsync("İç kod ya da tam kod içinde", "62 05");
        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudChipSet<MinMaxKind>>().Single().SelectedValueChanged.InvokeAsync(MinMaxKind.Above));
        html = await shop.HtmlAsync();

        Assert.All(["RLM-000009", "Pasif", "Min altı (2)", "Maks üstü (1)", "—"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal(new MinMaxQuery(MinMaxKind.Above, Store, "62 05"), shop.LevelQueries[^1]);
        Assert.Equal($"kind=above&skip=0&take=50&branchId={Store}&q=62%2005", shop.LevelQueries[^1].ToQueryString());
        var export = shop.Screen.Parts<ExcelExportButton>().Single();
        Assert.Equal(("min-alti-maks-ustu", InventoryPermissions.StockExport, $"branchId={Store}&kind=above&q=62%2005"), (export.Key, export.Permission, export.Query!()));
    }

    /// <summary>What the goods, the orders and the transfers of the location do is followed; a level of a card everywhere.</summary>
    [Fact]
    public async Task The_report_follows_what_changes_its_rows()
    {
        await using var shop = new Shop { Levels = _ => new(1, [Few], 1, 0) };
        await shop.ShowAsync<MinMaxPage>();
        await shop.ChooseAsync("Lokasyon", Store);
        foreach (var signal in new LiveSignal[]
        {
            new(LiveTopic.Stock, [], [], [Store]), new(LiveTopic.Transfers, [], [], [Depot, Store]), new(LiveTopic.Reservations, [], [], [Store]), new(LiveTopic.Catalog, [Few.ProductId], [], []),
        })
        {
            var before = shop.LevelQueries.Count;
            shop.Live.Send(signal);
            await shop.UntilAsync(() => shop.LevelQueries.Count > before);
        }

        var read = shop.LevelQueries.Count;
        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
        await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        Assert.Equal(read, shop.LevelQueries.Count);
    }

    /// <summary>K7: goods go from the first warehouse the user works at to the store of the device, or the first one.</summary>
    [Theory]
    [InlineData(null, "MAĞAZA")]
    [InlineData("ŞUBE", "ŞUBE")]
    [InlineData("DEPO2", "MAĞAZA")]
    public async Task The_first_warehouse_sends_to_the_store_of_the_device(string? device, string target)
    {
        await using var shop = new Shop { Device = device };
        await shop.ShowAsync<ReplenishmentPage>();

        Assert.Equal((Depot, shop.IdOf(target), null), Assert.Single(shop.Asked));
        Assert.Equal(["MAĞAZA", "DEPO"], shop.Choices("Gönderen")); // the others are only seen
        Assert.Equal(["MAĞAZA", "ŞUBE", "DEPO2"], shop.Choices("Teslim alan"));

        await shop.ChooseAsync("Gönderen", Store);
        Assert.Equal((Store, shop.IdOf("ŞUBE"), null), shop.Asked[^1]);
        Assert.Equal(["DEPO", "ŞUBE", "DEPO2"], shop.Choices("Teslim alan"));
    }

    /// <summary>A table on a computer; on a phone a card, which needs no sideways scrolling.</summary>
    [Theory]
    [InlineData(Breakpoint.Md)]
    [InlineData(Breakpoint.Xs)]
    public async Task A_row_shows_what_the_suggestion_was_made_of(Breakpoint width)
    {
        await using var shop = new Shop { Width = width, Offered = new([Bearing with { Free = 21, Suggested = 15 }], 1, 3) };
        await shop.ShowAsync<ReplenishmentPage>();
        var html = await shop.HtmlAsync();
        var phone = width == Breakpoint.Xs;
        Assert.Equal(!phone, html.Contains("<table", StringComparison.Ordinal));
        string[] figures = phone
            ? ["Satılabilir 4 · Yolda 6 · İstenen 5", "Min 10 / Maks 30 · Depoda boşta 21"]
            : ["<td>4</td>", "<td>6</td>", "<td>5</td>", "<td>10 / 30</td>", "<td>21</td>"];
        Assert.All(figures, text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.All(["İkmal Önerisi", "6205 ZZ", "RLM-000001", "SKF", ">Adet<", "0 seçili", "3 ürün min altında ama gönderende boşta mal yok", $"/min-maks-raporu?lokasyon={Store}"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal([15m], shop.Quantities);
        Assert.True(shop.Screen.Button("Transfer aç").Disabled);
        Assert.DoesNotContain("Depoda boşta: 21", html, StringComparison.Ordinal);

        // More than the sender has is asked for on purpose: said, not stopped.
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "22");
        Assert.Contains("Depoda boşta: 21", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.False(shop.Screen.Button("Transfer aç").Disabled);
        Assert.Contains("1 seçili", await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_to_send_says_where_to_go_instead()
    {
        await using var shop = new Shop { Offered = new([], 0, 0) };
        await shop.ShowAsync<ReplenishmentPage>();
        Assert.Contains(
            "Min altında gönderilecek ürün yok. Min/maks tanımlı olmayan ürünler için Transferler › Yeni transfer'i kullanın.", await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>K8: one transfer of the chosen rows, with the quantities on the screen in the card's base unit.</summary>
    [Fact]
    public async Task A_changed_quantity_is_what_the_transfer_asks_for()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.SelectAsync(Grease);
        await shop.Screen.TypeAsync("Miktar", "2,5", nth: 1);
        await shop.Screen.ClickAsync("Transfer aç");

        var sent = Assert.Single(shop.Sent);
        Assert.Equal((Depot, Store, null), (sent.SourceBranchId, sent.TargetBranchId, sent.Note));
        Assert.Equal([new(Bearing.ProductId, 15), new(Grease.ProductId, 2.5m)], sent.Lines!);
        Assert.False(string.IsNullOrEmpty(sent.IdempotencyKey));
        Assert.Equal($"https://localhost/transferler/{Shop.Opened}", shop.Address);
        Assert.Equal(2, shop.Asked.Count); // once shown, once just before the request
    }

    /// <summary>K8: somebody else sent the goods, or took them, since the list was read.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_suggestion_that_fell_is_not_sent(bool left)
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.SelectAsync(Grease);
        shop.Offered = left ? new([Grease], 1, 0) : new([Bearing with { Suggested = 9 }, Grease, Belt], 3, 0);
        await shop.Screen.ClickAsync("Transfer aç");

        Assert.Empty(shop.Sent);
        var html = await shop.HtmlAsync();
        Assert.Contains("Öneri değişti; gözden geçirip yeniden açın.", html, StringComparison.Ordinal);
        Assert.Equal(left, html.Contains("1 seçili ürün artık önerilmiyor", StringComparison.Ordinal));
        Assert.Equal(left ? [4m] : [9m, 4m, 7m], shop.Quantities);

        await shop.Screen.ClickAsync("Transfer aç");
        Assert.Equal(left ? [new(Grease.ProductId, 4)] : [new(Bearing.ProductId, 9), new(Grease.ProductId, 4)], Assert.Single(shop.Sent).Lines!);
    }

    /// <summary>A suggestion that rose, or fell for a row nobody chose, stops nothing; what was on the screen is sent.</summary>
    [Fact]
    public async Task Another_change_of_the_list_does_not_hold_the_sending()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        shop.Offered = new([Bearing with { Suggested = 18 }, Grease with { Suggested = 1 }], 2, 0);
        await shop.Screen.ClickAsync("Transfer aç");

        Assert.Equal([new(Bearing.ProductId, 15)], Assert.Single(shop.Sent).Lines!);
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_again_sends_nothing()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        shop.Unreadable = true;
        await shop.Screen.ClickAsync("Transfer aç");

        Assert.Empty(shop.Sent);
        Assert.Contains("Sunucuya ulaşılamadı.", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(1, shop.SelectedCount);

        shop.Unreadable = false;
        await shop.Screen.ClickAsync("Transfer aç");
        Assert.Single(shop.Sent);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>K8: the lost request may have opened its transfer, and the list would then hold the user back for that very transfer.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(502)]
    public async Task A_lost_answer_is_resent_with_the_same_key_without_rereading(int? status)
    {
        await using var shop = new Shop { Answer = await LostAsync(status) };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.ClickAsync("Transfer aç");
        Assert.Contains("işlem kaydedilmiş olabilir", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(shop.Screen.Buttons("Transfer aç"));

        // The transfer it opened takes the row off the list: neither the signal nor the second press reads it.
        var read = shop.Asked.Count;
        shop.Offered = new([Grease], 1, 0);
        shop.Live.Send(new LiveSignal(LiveTopic.Transfers, [], [], [Depot, Store]));
        await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        shop.Answer = null;
        await shop.Screen.ClickAsync("Yeniden gönder");

        Assert.Equal(read, shop.Asked.Count);
        Assert.Equal(2, shop.Sent.Count);
        Assert.Same(shop.Sent[0], shop.Sent[1]);
        Assert.Equal($"https://localhost/transferler/{Shop.Opened}", shop.Address);
    }

    [Fact]
    public async Task A_lost_request_that_is_given_up_leaves_nothing_chosen_and_says_where_to_look()
    {
        await using var shop = new Shop { Answer = await LostAsync(null) };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "3");
        await shop.Screen.ClickAsync("Transfer aç");
        var read = shop.Asked.Count;
        await shop.Screen.ClickAsync("Formu değiştir");

        Assert.Equal(read + 1, shop.Asked.Count);
        Assert.Equal(0, shop.SelectedCount);
        Assert.Equal([15m, 4m], shop.Quantities);
        Assert.Contains("Transfer için yanıt gelmedi; açılmış olabilir.", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.True(shop.Screen.Button("Transfer aç").Disabled);
    }

    /// <summary>What is on the screen while the request is on its way is what was sent; a signal that came meanwhile is read after a refusal.</summary>
    [Fact]
    public async Task The_list_stands_still_while_the_request_is_on_its_way()
    {
        var gate = new TaskCompletionSource();
        await using var shop = new Shop { Gate = gate.Task, Answer = new ApiResult { Errors = ["Ürün pasif."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].productId"] = ["Ürün pasif."] } } };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Grease);
        var sending = shop.Screen.ClickAsync("Transfer aç");
        await shop.UntilAsync(() => shop.Sent.Count == 1);
        var read = shop.Asked.Count;
        shop.Offered = new([Bearing with { Suggested = 20 }, Grease], 2, 0);
        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
        await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        Assert.Equal((read, true), (shop.Asked.Count, shop.Quantities.SequenceEqual([15m, 4m])));

        gate.SetResult();
        await sending;
        await shop.UntilAsync(() => shop.Asked.Count > read && shop.Quantities.SequenceEqual([20m, 4m]));
        Assert.Equal([null, "Ürün pasif."], shop.Screen.Parts<QuantityField>().Select(b => b.Error)); // the line of the request, at its row
        Assert.Equal(1, shop.SelectedCount);
    }

    /// <summary>A live read keeps the choice and what was typed; a quantity nobody touched follows its suggestion.</summary>
    [Fact]
    public async Task A_refresh_keeps_the_choice_and_what_was_typed()
    {
        await using var shop = new Shop { Offered = new([Bearing, Grease, Belt], 3, 0) };
        await shop.ShowAsync<ReplenishmentPage>();
        foreach (var item in new[] { Bearing, Grease, Belt })
        {
            await shop.SelectAsync(item);
        }

        await shop.Screen.TypeAsync("Miktar", "12");
        shop.Offered = new([Bearing with { Suggested = 20 }, Grease with { Suggested = 1.5m }], 2, 0);
        shop.Live.Send(new LiveSignal(LiveTopic.Reservations, [], [], [Depot]));
        await shop.UntilAsync(() => shop.Quantities.Count == 2);

        Assert.Equal([12m, 1.5m], shop.Quantities);
        Assert.Equal(["12", "1,5"], shop.Screen.Parts<NumberBox>().Select(b => b.GetState(x => x.Text)));
        Assert.Equal(2, shop.SelectedCount);
        Assert.Contains("1 seçili ürün artık önerilmiyor", await shop.HtmlAsync(), StringComparison.Ordinal);

        foreach (var signal in new LiveSignal[]
        {
            new(LiveTopic.Stock, [], [], [Store]), new(LiveTopic.Transfers, [], [], [Depot]), new(LiveTopic.Catalog, [Bearing.ProductId], [], []),
        })
        {
            var before = shop.Asked.Count;
            shop.Live.Send(signal);
            await shop.UntilAsync(() => shop.Asked.Count > before);
        }

        var read = shop.Asked.Count;
        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [shop.IdOf("ŞUBE")]));
        await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        Assert.Equal(read, shop.Asked.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_quantity_that_is_no_number_stops_the_sending(int row)
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "abc", nth: row);
        var read = shop.Asked.Count;
        var open = shop.Screen.Button("Transfer aç");
        if (!open.Disabled)
        {
            await shop.Screen.ClickAsync("Transfer aç");
        }

        Assert.Equal(row == 0, open.Disabled); // the chosen row has no quantity then
        Assert.Equal((0, read), (shop.Sent.Count, shop.Asked.Count));

        // Another list has other boxes: what stood in this one holds nobody back there.
        await shop.Screen.TypeAsync("İç kod ya da tam kod içinde", "62 05");
        await shop.SelectAsync(Bearing);
        await shop.Screen.ClickAsync("Transfer aç");
        Assert.Single(shop.Sent);
    }

    [Fact]
    public async Task Another_location_or_search_starts_the_choice_anew()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "3");
        await shop.Screen.TypeAsync("İç kod ya da tam kod içinde", " 62 05 ");
        Assert.Equal((Depot, Store, "62 05"), shop.Asked[^1]);
        Assert.Equal((0, 15m), (shop.SelectedCount, shop.Quantities[0]));

        await shop.SelectAsync(Bearing);
        await shop.ChooseAsync("Teslim alan", shop.IdOf("ŞUBE"));
        Assert.Equal((Depot, shop.IdOf("ŞUBE"), "62 05"), shop.Asked[^1]);
        Assert.Equal(0, shop.SelectedCount);
    }

    /// <summary>The server gives as many rows as one transfer takes; fifty of them are drawn, and all of them are chosen by one press.</summary>
    [Fact]
    public async Task Every_row_is_chosen_though_fifty_are_drawn()
    {
        var items = Enumerable.Range(1, 500).Select(i => Bearing with { ProductId = Guid.NewGuid(), InternalCode = $"RLM-{i:000000}", Suggested = i }).ToList();
        await using var shop = new Shop { Offered = new(items, 812, 0) };
        await shop.ShowAsync<ReplenishmentPage>();
        Assert.Contains("İlk 500 gösteriliyor (toplam 812)", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(50, shop.Quantities.Count);

        await shop.Screen.ClickAsync("Tümünü seç");
        Assert.Contains("500 seçili", await shop.HtmlAsync(), StringComparison.Ordinal);

        // A refusal of a row further down brings that row onto the screen.
        shop.Answer = new ApiResult { Errors = ["Ürün pasif."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[119].productId"] = ["Ürün pasif."] } };
        await shop.Screen.ClickAsync("Transfer aç");
        Assert.Equal(500, shop.Sent[0].Lines!.Count);
        Assert.Equal("Ürün pasif.", shop.Screen.Parts<QuantityField>().Single(b => b.Quantity == 120).Error);

        await shop.Screen.ClickAsync("Seçimi kaldır");
        Assert.Contains("0 seçili", await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>A cut connection, or a gateway that answered for the server.</summary>
    private static async Task<ApiResult> LostAsync(int? status) => status is { } code
        ? await ApiHttpTests.AnsweredAsync((HttpStatusCode)code, string.Empty)
        : new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    /// <summary>The two pages with their clients.</summary>
    private sealed class Shop : IAsyncDisposable
    {
        public static readonly Guid Opened = Guid.NewGuid();

        /// <summary>The user works at the first warehouse and the first store, and only sees the others.</summary>
        private static readonly IReadOnlyList<StockBranchSummary> Places =
        [
            new(Store, "MAĞAZA", "Çarşı Mağaza") { CanOperate = true },
            new(Depot, "DEPO", "Merkez Depo") { CanOperate = true, IsWarehouse = true },
            new(Guid.NewGuid(), "ŞUBE", "Sanayi Şubesi"),
            new(Guid.NewGuid(), "DEPO2", "Arka Depo") { IsWarehouse = true },
        ];

        private readonly TransferScreenTests.Navigation navigation = new();
        private HtmlRootComponent root;

        public Shop()
        {
            Screen = ComponentRenderer.CreateFor([InventoryPermissions.StockView, InventoryPermissions.StockExport, TransferPermissions.Create], services =>
            {
                services.AddSingleton<ILiveTransport>(Live);
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton(Fake.Of<IReplenishmentClient>((name, args) =>
                {
                    if (name == nameof(IReplenishmentClient.GetSuggestionsAsync))
                    {
                        Asked.Add(((Guid)args[0]!, (Guid)args[1]!, (string?)args[2]));
                        return Task.FromResult<object>(Unreadable
                            ? ApiResult<ReplenishmentList>.Failed(["Sunucuya ulaşılamadı."])
                            : ApiResult<ReplenishmentList>.Success(Offered));
                    }

                    LevelQueries.Add((MinMaxQuery)args[0]!);
                    return Task.FromResult<object>(ApiResult<MinMaxList>.Success(Levels(LevelQueries[^1])));
                }));
                services.AddSingleton(Fake.Of<IStockClient>((name, _) => Task.FromResult<object>(name == nameof(IStockClient.GetStockBranchesAsync)
                    ? ApiResult<IReadOnlyList<StockBranchSummary>>.Success(Places)
                    : throw new NotSupportedException(name))));
                services.AddSingleton<NavigationManager>(navigation);
                services.AddCascadingValue(_ => Width);
                services.AddSingleton(Fake.Of<ITransfersClient>(async (name, args) =>
                {
                    Assert.Equal(nameof(ITransfersClient.OpenAsync), name);
                    Sent.Add((OpenTransferRequest)args[0]!);
                    await Gate;
                    return Answer is { } refused ? ApiResult<TransferDetail>.Failed(refused) : ApiResult<TransferDetail>.Success(TransferScreenTests.OpenedAs(Opened));
                }));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.GetCurrentDeviceAsync)
                    ? Device is { } code
                        ? ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", Channels.Computer, IdOf(code)))
                        : ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."])
                    : throw new NotSupportedException(name))));
            });
        }

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        /// <summary>The report as the server answers it.</summary>
        public Func<MinMaxQuery, MinMaxList> Levels { get; init; } = _ => new(0, [], 0, 0);

        public List<MinMaxQuery> LevelQueries { get; } = [];

        /// <summary>The suggestions as the server has them now.</summary>
        public ReplenishmentList Offered { get; set; } = new([Bearing, Grease], 2, 0);

        public bool Unreadable { get; set; }

        /// <summary>Every read of the suggestions: from, to and the text searched for.</summary>
        public List<(Guid Source, Guid Target, string? Text)> Asked { get; } = [];

        public List<OpenTransferRequest> Sent { get; } = [];

        /// <summary>What an opening is answered with instead of being done.</summary>
        public ApiResult? Answer { get; set; }

        public Task Gate { get; init; } = Task.CompletedTask;

        /// <summary>The location of the approved device, by its code.</summary>
        public string? Device { get; init; }

        public string Address => navigation.Uri;

        public IReadOnlyList<decimal?> Quantities => [.. Screen.Parts<QuantityField>().Select(b => b.Quantity)];

        public int SelectedCount => Screen.Parts<MudCheckBox<bool>>().Count(b => b.GetState(x => x.Value));

        public Guid IdOf(string code) => Places.Single(p => p.Code == code).BranchId;

        /// <summary>The codes of the locations a box offers.</summary>
        public IReadOnlyList<string> Choices(string label)
        {
            // The select draws its own items only once it is open; what it is given says them at once.
            using var tree = new RenderTreeBuilder();
            Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == label).ChildContent!(tree);
            var frames = tree.GetFrames();
            return [.. frames.Array.Take(frames.Count)
                .Where(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "Value")
                .Select(f => Places.Single(p => p.BranchId == (Guid?)f.AttributeValue).Code)];
        }

        public Task SelectAsync(ReplenishmentItem item) => Screen.RunAsync(() => Screen.Parts<MudCheckBox<bool>>()
            .ElementAt(Offered.Items.ToList().FindIndex(i => i.ProductId == item.ProductId)).ValueChanged.InvokeAsync(true));

        /// <summary>How wide the screen is: a computer's, or a phone's (<see cref="Breakpoint.Xs"/>).</summary>
        public Breakpoint Width { get; init; } = Breakpoint.Md;

        public async Task ShowAsync<T>() where T : IComponent => root = await Screen.ShowAsync<T>([]);

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task ChooseAsync(string label, Guid? branchId) => Screen.RunAsync(() =>
            Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == label).ValueChanged.InvokeAsync(branchId));

        public async Task UntilAsync(Func<bool> seen)
        {
            for (var i = 0; i < 100 && !seen(); i++)
            {
                await Task.Delay(50);
            }

            Assert.True(seen(), "The screen did not follow.");
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
