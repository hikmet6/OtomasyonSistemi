using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Teslim al ve teslim et" on the order's page (T2-08, K12): one press writes the receipt and then the delivery of what of it went
/// to the order. Whatever goes wrong after the receipt, it is not written twice and the user knows where the goods lie.
/// </summary>
public sealed class TakeOverAndDeliverScreenTests
{
    private const string Both = "Teslim al ve teslim et";
    private const string Waits = "Mal teslim alındı; siparişin Gidecekler'inde teslimi bekliyor.";

    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Belt = Guid.NewGuid();
    private static readonly Guid Condition = Guid.NewGuid();
    private static readonly string[] All = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver, TransferPermissions.View, TransferPermissions.Receive];

    private static ApiResult Unanswered => new() { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    private static ApiResult Refused(string text) => new() { Errors = [text] };

    /// <summary>Only for who may do both at the shop, of an open order that has goods on the way; with two vehicles the user names one.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData(InventoryPermissions.ReservationsDeliver, false)]
    [InlineData(TransferPermissions.Receive, false)]
    [InlineData(TransferPermissions.View, false)]
    [InlineData("shop", false)]
    [InlineData("preparing", false)]
    [InlineData("nothing", false)]
    [InlineData("closed", false)]
    public async Task Is_offered_to_who_may_do_both_while_goods_are_on_the_way(string without, bool offered)
    {
        await using var place = new Place([.. All.Where(p => p != without)])
        {
            WorksAtShop = without != "shop",
            Fetches = [Fetch(First, without == "preparing" ? TransferStatus.Preparing : TransferStatus.OnTheWay, without == "nothing" ? 0 : 3)],
            IsOpen = without != "closed",
        };
        await place.ShowAsync();

        Assert.Equal(offered ? 1 : 0, place.Screen.Buttons(Both).Count);
    }

    [Fact]
    public async Task Of_two_vehicles_the_user_names_one()
    {
        await using var place = new Place(All) { Fetches = [Fetch(First, TransferStatus.OnTheWay, 3), Fetch(Second, TransferStatus.OnTheWay, 3)] };
        await place.ShowAsync();
        Assert.Empty(place.Screen.Buttons(Both));

        await place.OpenAsync($"{Both}: {CodeOf(Second)}");
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Equal(Second, Assert.Single(place.Received).Transfer);
    }

    /// <summary>F-4: filled in with what was sent, one press writes both; the delivery is exactly what went to the order.</summary>
    [Theory]
    [InlineData("3", 3, 3)]
    [InlineData("2", 2, 2)]
    [InlineData("3", 3, 1)]
    public async Task One_press_takes_over_and_gives_what_is_the_orders(string typed, int came, int forOrder)
    {
        await using var place = new Place(All) { ForOrder = forOrder };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        Assert.Equal(3m, place.Screen.Parts<QuantityField>().Single().Quantity);
        await place.Screen.TypeAsync("Gelen", typed);
        await place.Screen.TypeAsync("Teslim alan", "Mehmet Usta");
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Equal(new TransferGoodsLine(Bearing, Condition, came), Assert.Single(Assert.Single(place.Received).Request.Lines!));
        var delivery = Assert.Single(place.Delivered);
        Assert.Equal(new DeliverLine(Bearing, forOrder), Assert.Single(delivery.Lines!));
        Assert.Equal("Mehmet Usta", delivery.ReceivedBy);
        Assert.NotEqual(place.Received[0].Request.IdempotencyKey, delivery.IdempotencyKey);
        Assert.Equal(["receive", "deliver"], place.Calls);
        Assert.Equal("Teslim alındı ve teslim edildi.", Assert.Single(place.Said));
        Assert.Empty(place.Screen.Parts<MudDialogContainer>());
    }

    /// <summary>Goods that lay ready before are said, and go along only when the user says so.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_that_were_ready_go_along_only_when_asked(bool along)
    {
        await using var place = new Place(All) { Ready = 2 };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        Assert.Contains("Siparişin başka hazır malı da var: 2 Adet 6205, 2 Adet SPB 2000.", await place.WindowsAsync(), StringComparison.Ordinal);
        if (along)
        {
            await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(true));
        }

        await place.Screen.ClickAsync(Both, first: false);

        Assert.Equal(along ? [new DeliverLine(Bearing, 5), new DeliverLine(Belt, 2)] : [new DeliverLine(Bearing, 3)], Assert.Single(place.Delivered).Lines!);
    }

    /// <summary>A refused receipt writes nothing and gives nothing; put right, it goes as a new one.</summary>
    [Fact]
    public async Task A_refused_receipt_gives_nothing()
    {
        await using var place = new Place(All) { ReceiveAnswer = Refused("Yolda bu kadar yok.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        Assert.Empty(place.Delivered);
        Assert.Contains("Yolda bu kadar yok.", await place.WindowsAsync(), StringComparison.Ordinal);

        place.ReceiveAnswer = null;
        await place.Screen.ClickAsync(Both, first: false);
        Assert.NotEqual(place.Received[0].Request.IdempotencyKey, place.Received[1].Request.IdempotencyKey);
        Assert.Single(place.Delivered);
    }

    [Fact]
    public async Task A_lost_receipt_goes_again_as_it_was_and_the_delivery_follows()
    {
        await using var place = new Place(All) { ReceiveAnswer = Unanswered };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        Assert.True(place.Screen.Parts<QuantityField>().Single().Disabled);
        Assert.Empty(place.Delivered);

        place.ReceiveAnswer = null;
        await place.Screen.ClickAsync("Yeniden gönder");

        Assert.Same(place.Received[0].Request, place.Received[1].Request);
        Assert.Single(place.Delivered);
    }

    /// <summary>The goods are the shop's by then: the window says so and where they wait, and only the delivery goes again.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_goes_wrong_after_the_receipt_does_not_write_it_again(bool lost)
    {
        await using var place = new Place(All) { DeliverAnswer = lost ? Unanswered : Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);

        var said = await place.WindowsAsync();
        Assert.Contains("Mal teslim alındı ve siparişin Gidecekler'inde bekliyor.", said, StringComparison.Ordinal);
        Assert.Contains(lost ? "Müşteriye teslimin yanıtı gelmedi." : "Müşteriye teslim yazılmadı.", said, StringComparison.Ordinal);
        Assert.Contains("Teslim edilecek: <b>3 Adet 6205</b>", said, StringComparison.Ordinal);
        Assert.Empty(place.Screen.Parts<QuantityField>());

        await place.Screen.ClickAsync(lost ? "Yeniden gönder" : "Teslim et", first: false);
        place.DeliverAnswer = null;
        await place.Screen.ClickAsync(lost ? "Yeniden gönder" : "Teslim et", first: false);

        Assert.Single(place.Received);
        Assert.Equal(3, place.Delivered.Count);
        Assert.Equal(lost ? 1 : 3, place.Delivered.Select(d => d.IdempotencyKey).Distinct().Count());
        Assert.All(place.Delivered, d => Assert.Equal([new DeliverLine(Bearing, 3)], d.Lines!));
        Assert.Equal("Teslim alındı ve teslim edildi.", Assert.Single(place.Said));
    }

    /// <summary>Closed instead, the page says where the goods wait; its "Teslim et" gives them.</summary>
    [Fact]
    public async Task Closed_after_the_receipt_the_page_says_where_the_goods_wait()
    {
        await using var place = new Place(All) { DeliverAnswer = Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        place.Ready = 3;
        await place.Screen.ClickAsync("Kapat");

        await place.UntilAsync(() => place.Said.Count > 0);
        Assert.Equal(Waits, Assert.Single(place.Said));
        Assert.NotEmpty(place.Screen.Buttons("Teslim et"));
    }

    /// <summary>The answer of the delivery was lost and the window closed: the order says whether the goods were given, whatever else lies ready.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Closed_on_a_lost_delivery_the_order_says_whether_it_was_given(bool given)
    {
        await using var place = new Place(All) { DeliverAnswer = Unanswered, Ready = 2 };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        place.Given = given ? 3 : 0;
        await place.Screen.ClickAsync("Kapat");

        await place.UntilAsync(() => place.Said.Any(s => s.StartsWith("Mal teslim alındı", StringComparison.Ordinal)));
        Assert.Equal(["MS-000042 · Teslim et için yanıt gelmedi; kaydedilmiş olabilir. Siparişi açıp bakın.", given ? "Mal teslim alındı ve teslim edilmiş." : Waits],
            place.Said.Order(StringComparer.Ordinal));
    }

    /// <summary>The order needs nothing any more: what came is in Gelenler, and there is nothing to give.</summary>
    [Fact]
    public async Task Nothing_for_the_order_gives_nothing()
    {
        await using var place = new Place(All) { ForOrder = 0 };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Empty(place.Delivered);
        await place.UntilAsync(() => place.Said.Count > 0);
        Assert.Equal("Mal teslim alındı; siparişe gereken bir şey kalmadığı için Gelenler'de.", Assert.Single(place.Said));
    }

    [Fact]
    public async Task An_unreadable_quantity_writes_nothing()
    {
        await using var place = new Place(All) { InTwoConditions = true };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.TypeAsync("Gelen", "abc", nth: 1);
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Empty(place.Calls);
    }

    /// <summary>The page was left while the receipt was on its way: nobody hands the goods out any more, and the user reads where they lie.</summary>
    [Fact]
    public async Task Left_during_the_receipt_nothing_is_given()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var place = new Place(All) { Gate = gate.Task };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        var pressed = place.Screen.ClickAsync(Both, first: false);
        await place.UntilAsync(() => place.Received.Count == 1);
        await place.Screen.LeaveAsync<MudDialogProvider>();
        gate.SetResult();
        await pressed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Empty(place.Delivered);
        Assert.Equal($"{CodeOf(First)} · {Waits}", Assert.Single(place.Said));
    }

    private static string CodeOf(Guid transfer) => transfer == First ? "TR-000007" : "TR-000008";

    private static OrderFetch Fetch(Guid transfer, TransferStatus status, decimal coming) =>
        new(transfer, CodeOf(transfer), Guid.NewGuid(), "DEPO", status, default, [new OrderFetchLine(Bearing, 3, coming)]);

    private sealed class Place : IAsyncDisposable
    {
        private readonly TransferScreenTests.Navigation navigation = new();
        private HtmlRootComponent windows;

        public Place(IReadOnlyList<string> may) => Screen = ComponentRenderer.CreateFor(may, services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
            services.AddSingleton(Fake.Of<IOrdersClient>((name, args) =>
            {
                if (name == nameof(IOrdersClient.GetAsync))
                {
                    return Task.FromResult<object>(ApiResult<OrderDetail>.Success(Now));
                }

                Assert.Equal(nameof(IOrdersClient.DeliverAsync), name);
                Calls.Add("deliver");
                Delivered.Add((DeliverOrderRequest)args[1]!);
                return Task.FromResult<object>(DeliverAnswer is { } refusal ? ApiResult<OrderOperationResult>.Failed(refusal)
                    : ApiResult<OrderOperationResult>.Success(new OrderOperationResult(Now, new StockOperationResult(Guid.NewGuid(), false, []))));
            }));
            services.AddSingleton(Fake.Of<ITransfersClient>(async (name, args) =>
            {
                if (name == nameof(ITransfersClient.GetAsync))
                {
                    return ApiResult<TransferDetail>.Success(Vehicle((Guid)args[0]!));
                }

                Assert.Equal(nameof(ITransfersClient.ReceiveAsync), name);
                Calls.Add("receive");
                Received.Add(((Guid)args[0]!, (ReceiveTransferRequest)args[1]!));
                await Gate;
                return ReceiveAnswer is { } refusal ? ApiResult<TransferOperationResult>.Failed(refusal)
                    : ApiResult<TransferOperationResult>.Success(new TransferOperationResult(Vehicle((Guid)args[0]!), new StockOperationResult(Guid.NewGuid(), false, []))
                    {
                        ForOrder = ForOrder > 0 ? [new OrderQuantity(Bearing, ForOrder)] : [],
                    });
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Shop, "MGZ", "Mağaza", WorksAtShop, 1, 1)]))));
            services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name)));
        });

        public ComponentRenderer Screen { get; }

        public bool WorksAtShop { get; init; } = true;

        public bool IsOpen { get; init; } = true;

        /// <summary>The bearing comes boxed and unboxed, so in two rows.</summary>
        public bool InTwoConditions { get; init; }

        public IReadOnlyList<OrderFetch> Fetches { get; init; } = [Fetch(First, TransferStatus.OnTheWay, 3)];

        /// <summary>What of the receipt goes to the order.</summary>
        public decimal ForOrder { get; init; } = 3;

        /// <summary>What lies in the order's Gidecekler of each product.</summary>
        public decimal Ready { get; set; }

        /// <summary>What of the bearing the order says was given.</summary>
        public decimal Given { get; set; }

        public ApiResult? ReceiveAnswer { get; set; }

        public ApiResult? DeliverAnswer { get; set; }

        public Task Gate { get; init; } = Task.CompletedTask;

        public List<string> Calls { get; } = [];

        public List<(Guid Transfer, ReceiveTransferRequest Request)> Received { get; } = [];

        public List<DeliverOrderRequest> Delivered { get; } = [];

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        private OrderDetail Now => new(
            new OrderListItem(Order, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Shop, "MGZ", Guid.NewGuid(), "C-1", "Çelik Makina", default, null, false, IsOpen, 2, null)
            {
                Version = [7],
            },
            [Line(Bearing, "RLM-1", "6205"), Line(Belt, "KYS-1", "SPB 2000")])
        {
            Fetches = Fetches,
        };

        private OrderLine Line(Guid product, string code, string name) =>
            new(product, code, name, Guid.NewGuid(), "Adet", 0, product == Bearing ? Given : 0, 0, Ready, null, null) { Quantity = 5, InOutgoing = Ready, Coming = product == Bearing ? 3 : 0 };

        private TransferDetail Vehicle(Guid id) => new(
            new TransferItem(id, CodeOf(id), Guid.NewGuid(), "DEPO", Shop, "MGZ", TransferStatus.OnTheWay, null, default, "Ayşe", null, null, 1) { Order = new TransferOrder(Order, "MS-000042", OrderPriority.Urgent, true) { CanOpen = true } },
            [new TransferLineInfo(Bearing, "RLM-1", "6205", Guid.NewGuid(), "Adet", 3, 0, 3, 0, 3)], null, null, null)
        {
            Goods = [new TransferGoods(Bearing, "RLM-1", "6205", "Adet", false, Condition, "Kutulu", 0, 3, 0, 3),
                .. InTwoConditions ? [new TransferGoods(Bearing, "RLM-1", "6205", "Adet", false, Guid.NewGuid(), "Kutusuz", 0, 3, 0, 3)] : Array.Empty<TransferGoods>()],
            CanReceive = true,
        };

        public async Task ShowAsync()
        {
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            await Screen.ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = Order });
        }

        /// <summary>Opens the window; the button is done only when it closes, so it is not waited for.</summary>
        public async Task OpenAsync(string button)
        {
            _ = Screen.ClickAsync(button);
            await UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == 1);
        }

        public Task<string> WindowsAsync() => Screen.HtmlAsync(windows);

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 100 && !done(); i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
