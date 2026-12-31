using System.Reflection;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Teslim et" as it is used (T2-04, P-14, P-15, P-18): it opens ready to send, cannot be closed while it sends, keeps what
/// was typed after a refusal, and a send repeated after a lost answer is the same delivery.
/// </summary>
public sealed class DeliveryWindowTests
{
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly BinInfo ShelfA = new(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo ShelfB = ShelfA with { Id = Guid.NewGuid(), Code = "AA02" };

    private static OrderLine Line(string code, decimal quantity, decimal outgoing = 0, decimal allocated = 0) =>
        new(Guid.NewGuid(), code, "D " + code, Guid.NewGuid(), "Adet", 0, 0, 0, outgoing, null, null) { Quantity = quantity, InOutgoing = outgoing, Allocated = allocated };

    private static PickSuggestionInfo Suggest(BinInfo bin, decimal take) => new(bin.Id, bin.Code, Branch, Guid.NewGuid(), Guid.NewGuid(), default, take, take);

    [Fact]
    public async Task Goods_nobody_picked_come_with_their_shelves_so_the_window_can_be_sent_as_it_opens()
    {
        await using var window = await Window.OpenAsync([Line("A", 5, allocated: 5)], [Suggest(ShelfA, 2), Suggest(ShelfA, 1), Suggest(ShelfB, 2)]);

        await window.Screen.ClickAsync("Teslim et");

        Assert.Equal([(ShelfA.Id, 3m), (ShelfB.Id, 2m)], window.Taken(0));
    }

    /// <summary>Goods that lie ready have no shelf box: what the server says of the place they are taken from is said by the window itself.</summary>
    [Fact]
    public async Task A_refused_place_of_goods_that_lie_ready_is_said_by_the_window()
    {
        const string counted = "Gidecekler sayımda; sayım bitene kadar mal çıkışı kilitli.";
        await using var window = await Window.OpenAsync([Line("A", 5, outgoing: 5)], []);
        window.Answer = new ApiResult { Errors = [counted], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].fromBinId"] = [counted] } };

        await window.Screen.ClickAsync("Teslim et");

        DialogRefusalTests.AssertBesideTheButtons($"Satır 1: {counted}", await window.HtmlAsync());
    }

    /// <summary>The suggestions go on to other locations when the order's own has too little (P-23); a delivery takes none from there.</summary>
    [Fact]
    public async Task A_shelf_of_another_location_is_never_filled_in()
    {
        var away = Suggest(ShelfA with { Id = Guid.NewGuid() }, 3) with { BranchId = Guid.NewGuid() };
        await using var window = await Window.OpenAsync([Line("A", 5, allocated: 5)], [Suggest(ShelfB, 2), away]);
        await window.Screen.ClickAsync("Teslim et");
        Assert.Equal([(ShelfB.Id, 2m)], window.Taken(0));

        await using var none = await Window.OpenAsync([Line("A", 5, allocated: 5)], [away]);
        Assert.True(none.Screen.Button("Teslim et").Disabled);
        Assert.Contains("Raf seçin.", await none.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>P-27: a long order does not wait for its products one after another, nor ask for all of them at once.</summary>
    [Fact]
    public async Task Shelves_are_read_a_few_products_at_a_time()
    {
        var gate = new TaskCompletionSource();
        var (open, most) = (0, 0);
        var opening = Window.OpenAsync([.. Enumerable.Range(1, 9).Select(i => Line("P" + i, 5, allocated: 5))], async _ =>
        {
            most = Math.Max(most, ++open);
            await gate.Task;
            open--;
            return [Suggest(ShelfA, 5)];
        });

        // Answered only once the first ones are asked for: on a slow computer the window is not drawn yet.
        await UntilAsync(() => most >= 4);
        gate.SetResult();
        await using var window = await opening;

        await window.ReadyAsync();
        Assert.Equal(4, most);
        await window.Screen.ClickAsync("Teslim et");
        Assert.Equal(Enumerable.Repeat(((Guid?)ShelfA.Id, 5m), 9), window.Taken(0));
    }

    [Fact]
    public async Task A_quantity_changed_before_the_shelves_answered_is_asked_again()
    {
        var gate = new TaskCompletionSource();
        List<decimal> asked = [];
        await using var window = await Window.OpenAsync([Line("A", 5, allocated: 5)], async wanted =>
        {
            asked.Add(wanted);
            await (asked.Count == 1 ? gate.Task : Task.CompletedTask);
            return [Suggest(ShelfA, 1), Suggest(ShelfB, wanted - 1)];
        });
        await window.Screen.TypeAsync("Teslim (Adet)", "3");
        await window.Screen.RunAsync(() =>
        {
            gate.SetResult();
            return Task.CompletedTask;
        });

        await window.ReadyAsync();
        Assert.Equal([5m, 3m], asked);
        await window.Screen.ClickAsync("Teslim et");
        Assert.Equal([(ShelfA.Id, 1m), (ShelfB.Id, 2m)], window.Taken(0));
    }

    [Fact]
    public async Task The_suggested_shelf_can_be_changed_and_without_one_the_window_asks()
    {
        await using var window = await Window.OpenAsync([Line("A", 5, allocated: 5)], [Suggest(ShelfA, 5)]);
        await window.BinAsync(0, ShelfB);
        await window.Screen.ClickAsync("Teslim et");
        Assert.Equal([(ShelfB.Id, 5m)], window.Taken(0));

        await using var unknown = await Window.OpenAsync([Line("A", 5, allocated: 5)], []);
        Assert.True(unknown.Screen.Button("Teslim et").Disabled);
        Assert.Contains("Raf seçin.", await unknown.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_quantity_typed_in_the_window_decides_whether_it_can_be_sent_and_goes_out()
    {
        await using var window = await Window.OpenAsync([Line("A", 5, allocated: 5)], []);
        Assert.True(window.Screen.Button("Teslim et").Disabled); // no shelf
        await window.Screen.TypeAsync("Teslim (Adet)", "0");
        Assert.False(window.Screen.Button("Teslim et").Disabled); // nothing is taken, so no shelf is missing
        await window.Screen.TypeAsync("Teslim (Adet)", "4");
        Assert.True(window.Screen.Button("Teslim et").Disabled);

        await window.BinAsync(0, ShelfB);
        await window.Screen.ClickAsync("Teslim et");
        Assert.Equal([(ShelfB.Id, 4m)], window.Taken(0));
    }

    [Fact]
    public async Task Raftan_ver_names_the_shelves_the_other_rows_leave()
    {
        var line = Line("A", 9, outgoing: 2, allocated: 7);
        await using var window = await Window.OpenAsync([line], [Suggest(ShelfA, 4), Suggest(ShelfB, 3)]);

        await window.Screen.ClickAsync("Raftan ver: D A"); // both shelves, one row each
        await window.Screen.ClickAsync("Teslim et");
        Assert.Equal([(null, 2m), (ShelfA.Id, 4m), (ShelfB.Id, 3m)], window.Taken(0));

        // A row that already empties AA01 leaves AA02, and never more than was asked for.
        var row = new DeliverRow(line, fromShelf: true) { Bin = ShelfA, Quantity = 4 };
        Assert.Equal([("AA02", 3m)], DeliverRow.Places(3, [Suggest(ShelfA, 4), Suggest(ShelfB, 3)], [row], Branch, "DEPO").Select(p => (p.Bin.Code, p.Quantity)));
        Assert.Equal([("AA02", 1m)], DeliverRow.Places(1, [Suggest(ShelfB, 5)], [row], Branch, "DEPO").Select(p => (p.Bin.Code, p.Quantity)));
    }

    [Fact]
    public async Task While_the_delivery_is_being_sent_nothing_closes_the_window_and_after_a_refusal_everything_does()
    {
        await using var window = await Window.OpenAsync([Line("A", 5, outgoing: 3)], []);
        var gate = new TaskCompletionSource();
        window.Gate = gate.Task;
        window.Answer = new ApiResult { Errors = ["Mal yetmiyor."] };

        var send = window.Screen.ClickAsync("Teslim et");
        Assert.True(window.Screen.Button("Vazgeç").Disabled);
        await window.EscapeAsync();
        await window.BesideAsync();
        Assert.Contains("Teslim alan", await window.HtmlAsync(), StringComparison.Ordinal);

        gate.SetResult();
        await send;
        Assert.Contains("Mal yetmiyor.", await window.HtmlAsync(), StringComparison.Ordinal);
        Assert.False(window.Screen.Button("Vazgeç").Disabled);
        await window.EscapeAsync();
        Assert.DoesNotContain("Teslim alan", await window.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lost_answer_keeps_what_was_typed_and_is_sent_again_as_the_same_delivery()
    {
        await using var window = await Window.OpenAsync([Line("A", 5, outgoing: 3)], []);
        await window.ReceiverAsync("Mehmet Usta");
        window.Answer = new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await window.Screen.ClickAsync("Teslim et");
        Assert.Contains("Mehmet Usta", await window.HtmlAsync(), StringComparison.Ordinal);

        window.Answer = null;
        await window.Screen.ClickAsync("Teslim et");

        Assert.Equal((window.Sent[0].IdempotencyKey, "Mehmet Usta"), (window.Sent[1].IdempotencyKey, window.Sent[1].ReceivedBy));
    }

    [Fact]
    public async Task A_double_tap_delivers_once()
    {
        await using var window = await Window.OpenAsync([Line("A", 5, outgoing: 3)], []);
        var gate = new TaskCompletionSource();
        window.Gate = gate.Task;
        var button = window.Screen.Button("Teslim et");
        var both = window.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(null), button.OnClick.InvokeAsync(null)));
        gate.SetResult();
        await both;

        Assert.Single(window.Sent);
    }

    [Fact]
    public async Task Past_the_allocation_goes_the_very_delivery_that_was_refused()
    {
        await using var window = await Window.OpenAsync([Line("A", 5, outgoing: 3)], []);
        window.Answer = new ApiResult { Errors = ["Mal başka siparişe tahsisli."], Orders = [new AllocatedOrder(Guid.NewGuid(), "MS-000007", 2)] };
        await window.Screen.ClickAsync("Tamamını teslim et");
        window.Answer = null;
        await window.Screen.RunAsync(() => window.Screen.Parts<OperationErrorBand>().Single().OnOverride.InvokeAsync());

        Assert.Equal([false, true], window.Sent.Select(r => r.OverrideAllocation));
        Assert.Equal(window.Taken(0), window.Taken(1));
        Assert.NotEqual(window.Sent[0].IdempotencyKey, window.Sent[1].IdempotencyKey);
    }

    /// <summary>A movement offers the price as the server says (browser check B-7): the correction, only the history, or nothing.</summary>
    [Fact]
    public async Task A_movement_offers_to_write_a_price_or_to_see_its_history_only_where_there_is_something_to_do()
    {
        Assert.Contains("aria-label=\"Fiyatı düzelt\"", await MovementAsync(canWrite: true, corrected: true), StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Fiyat geçmişi\"", await MovementAsync(canWrite: false, corrected: true), StringComparison.Ordinal);
        var nothing = await MovementAsync(canWrite: false, corrected: false);
        Assert.Contains("Satış fiyatı", nothing, StringComparison.Ordinal);
        Assert.All(["Fiyatı düzelt", "Fiyat geçmişi"], text => Assert.DoesNotContain(text, nothing, StringComparison.Ordinal));

        static async Task<string> MovementAsync(bool canWrite, bool corrected)
        {
            var (id, product) = (Guid.NewGuid(), Guid.NewGuid());
            var sale = new MovementDetail(
                new MovementRow(id, default, (int)MovementKind.Sale, "Satış", null, null, null, null, null, null, null, 0, id, "Satış", null, Branch, "DEPO", 1, "6205", null, null),
                [new MovementLineRow(id, 1, default, (int)MovementKind.Sale, "Satış", null, null, null, null, null, null, 0, id, "Satış", null, Branch, "DEPO", product, "RLM-1", "6205",
                    1, "Adet", null, null, "1 Adet", null, "AA01", null, "Müşteri", null, null, null, null, null)], 1, CanReverse: false);
            await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.PriceView], services =>
            {
                services.AddSingleton(Fake.Of<IReportsClient>((_, _) => Task.FromResult<object>(ApiResult<MovementDetail>.Success(sale))));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<SalePriceState>>.Success([new SalePriceState(product, canWrite, corrected)]))));
            });
            var root = await screen.ShowAsync<MudDialogProvider>([]);
            await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<MovementDetailDialog>("Hareket", new DialogParameters { ["MovementId"] = id }));
            return await screen.HtmlAsync(root);
        }
    }

    /// <summary>Waits for what the window does on its own, on a busy computer too; the test's own assertion says what is missing.</summary>
    private static async Task UntilAsync(Func<bool> seen)
    {
        for (var i = 0; i < 500 && !seen(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>The window over an order, with the server behind it.</summary>
    private sealed class Window : IAsyncDisposable
    {
        private readonly OrderDetail order;
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root;

        private Window(OrderLine[] lines, Func<decimal, Task<PickSuggestionInfo[]>> suggest)
        {
            order = new OrderDetail(
                new OrderListItem(Guid.NewGuid(), "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Branch, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina",
                    DateTimeOffset.UnixEpoch, null, false, true, lines.Length, null) { Version = [7] }, lines);
            Screen = ComponentRenderer.CreateFor([InventoryPermissions.ReservationsDeliver], services =>
            {
                services.AddSingleton(Fake.Of<IOrdersClient>(async (name, args) =>
                {
                    Assert.Equal(nameof(IOrdersClient.DeliverAsync), name);
                    Sent.Add((DeliverOrderRequest)args[1]!);
                    await Gate;
                    return Answer is { } refused ? ApiResult<OrderOperationResult>.Failed(refused) : ApiResult<OrderOperationResult>.Success(new OrderOperationResult(order, null));
                }));
                services.AddSingleton(Fake.Of<IStockOperationsClient>(async (_, args) => ApiResult<IReadOnlyList<PickSuggestionInfo>>.Success(await suggest((decimal)args[1]!))));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => throw new NotSupportedException(name)));
            });
        }

        public ComponentRenderer Screen { get; }

        public List<DeliverOrderRequest> Sent { get; } = [];

        /// <summary>What a delivery is refused with; null writes it.</summary>
        public ApiResult? Answer { get; set; }

        public Task Gate { get; set; } = Task.CompletedTask;

        public static Task<Window> OpenAsync(OrderLine[] lines, PickSuggestionInfo[] suggestions) => OpenAsync(lines, _ => Task.FromResult(suggestions));

        /// <summary><paramref name="suggest"/>: what the smart pick answers for a quantity; the window is open before it has.</summary>
        public static async Task<Window> OpenAsync(OrderLine[] lines, Func<decimal, Task<PickSuggestionInfo[]>> suggest)
        {
            var window = new Window(lines, suggest);
            window.root = await window.Screen.ShowAsync<MudDialogProvider>([]);
            await window.Screen.RunAsync(() => window.Screen.Service<IDialogService>().ShowAsync<DeliverOrderDialog>(
                "Teslim et", new DialogParameters { ["Order"] = window.order }, new DialogOptions { CloseOnEscapeKey = true }));
            return window;
        }

        public IEnumerable<(Guid?, decimal)> Taken(int send) => Sent[send].Lines!.Select(l => (l.FromBinId, l.Quantity));

        /// <summary>Waits until the window is drawn and every shelf row has its answer, so it can be sent.</summary>
        public Task ReadyAsync() => UntilAsync(() => Screen.Buttons("Teslim et") is [{ Disabled: false }]);

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task BinAsync(int row, BinInfo bin) => Screen.RunAsync(() => Screen.Parts<BinPicker>()[row].ValueChanged.InvokeAsync(bin));

        public Task ReceiverAsync(string name) => Screen.TypeAsync("Teslim alan", name);

        /// <summary>Esc, as the control library's key listener hands it to the window.</summary>
        public Task EscapeAsync() => HandleAsync("HandleEscapeAsync");

        /// <summary>A click beside the window.</summary>
        public Task BesideAsync() => HandleAsync("HandleBackgroundClickAsync", new MouseEventArgs());

        // The library's own handlers: a browser would reach them through its scripts.
        private Task HandleAsync(string handler, params object[] args)
        {
            var container = Screen.Parts<MudDialogContainer>().Single();
            var method = typeof(MudDialogContainer).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)!;
            return Screen.RunAsync(() => (Task)method.Invoke(container, args)!);
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
