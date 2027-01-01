using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The delivery day of an order, in the three forms that send one. The library gives no day for a text it cannot read: a new order went
/// without the day that stood in its box, and "Bilgileri düzenle" took the stored one away.
/// </summary>
public sealed class OrderDayScreenTests
{
    private const string Box = "Teslim tarihi";
    private const string Unreadable = "Tarih okunamadı";

    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly DateOnly Today = ReservationDates.Today(DateTimeOffset.UtcNow);

    public static TheoryData<Form> Forms => [Form.New, Form.Convert, Form.Edit];

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_delivery_day_nobody_can_read_stops_the_form(Form form)
    {
        await using var desk = new Desk(form);
        await desk.OpenAsync();
        var day = Today.AddDays(5);
        foreach (var typed in new[] { "32.01.2027", $"{day:d.M.yy}x", "yarın" })
        {
            await desk.Screen.TypeAsync(Box, typed);
            await desk.SendAsync();

            Assert.Empty(desk.Sent);
            Assert.Contains(Unreadable, await desk.HtmlAsync(), StringComparison.Ordinal);
        }

        await desk.Screen.TypeAsync(Box, $"{day:dd.MM.yyyy}");
        Assert.DoesNotContain(Unreadable, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.SendAsync();

        Assert.Equal([day], desk.Sent);
    }

    /// <summary>A box that was emptied is no unread one: the order has no day then.</summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task An_emptied_day_is_sent_as_none(Form form)
    {
        await using var desk = new Desk(form);
        await desk.OpenAsync();
        await desk.Screen.TypeAsync(Box, "yarın");
        await desk.Screen.TypeAsync(Box, string.Empty);
        await desk.SendAsync();

        Assert.Equal([null], desk.Sent);
    }

    /// <summary>A day before or after those the calendar offers is read as typed; the server says at the box why it cannot be.</summary>
    [Theory]
    [InlineData(Form.New, -1)]
    [InlineData(Form.New, OrderLimits.MaxDeliveryDays + 1)]
    [InlineData(Form.Convert, -1)]
    [InlineData(Form.Convert, OrderLimits.MaxDeliveryDays + 1)]
    [InlineData(Form.Edit, -30)]
    [InlineData(Form.Edit, OrderLimits.MaxDeliveryDays + 1)]
    public async Task A_day_out_of_range_goes_to_the_server_and_its_refusal_stands_at_the_box(Form form, int days)
    {
        await using var desk = new Desk(form) { Refusal = "Teslim tarihi bu aralıkta olamaz." };
        await desk.OpenAsync();
        await desk.Screen.TypeAsync(Box, $"{Today.AddDays(days):dd.MM.yyyy}");
        await desk.SendAsync();

        Assert.Equal([Today.AddDays(days)], desk.Sent);
        var box = desk.Screen.Parts<MudDatePicker>().Single();
        Assert.Equal((true, desk.Refusal), (box.GetState(b => b.Error), box.GetState(b => b.ErrorText)));
    }

    [Theory]
    [InlineData(-3)] // gone: it may stay
    [InlineData(3)]
    public async Task The_edit_window_keeps_the_stored_day_and_offers_none_before_it_or_today(int days)
    {
        await using var desk = new Desk(Form.Edit) { Stored = Today.AddDays(days) };
        await desk.OpenAsync();
        var box = desk.Screen.Parts<MudDatePicker>().Single();
        Assert.Equal(
            (ReservationDates.Picker(days < 0 ? Today.AddDays(days) : Today), ReservationDates.Picker(Today.AddDays(OrderLimits.MaxDeliveryDays))),
            (box.GetState(b => b.MinDate), box.GetState(b => b.MaxDate)));
        Assert.Contains("mt-2", box.Class, StringComparison.Ordinal);

        await desk.SendAsync();
        Assert.Equal([Today.AddDays(days)], desk.Sent);
    }

    public enum Form
    {
        New,
        Convert,
        Edit,
    }

    private sealed class Desk : IAsyncDisposable
    {
        private readonly Form form;
        private HtmlRootComponent root;

        public Desk(Form form)
        {
            this.form = form;
            Screen = ComponentRenderer.CreateFor([InventoryPermissions.ReservationsCreate], services =>
            {
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Merkez Depo", true, 2, 2)]),
                    nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                    nameof(IInventoryClient.GetBinsAsync) => ApiResult<IReadOnlyList<BinInfo>>.Success([]),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["okunamadı"]))));
                services.AddSingleton(Fake.Of<IOrdersClient>((name, args) =>
                {
                    Sent.Add(name switch
                    {
                        nameof(IOrdersClient.CreateAsync) => ((CreateOrderRequest)args[0]!).DeliveryDate,
                        nameof(IOrdersClient.ConvertAsync) => ((ConvertOrderRequest)args[1]!).DeliveryDate,
                        nameof(IOrdersClient.UpdateAsync) => ((UpdateOrderRequest)args[1]!).DeliveryDate,
                        _ => throw new NotSupportedException(name),
                    });
                    var refused = new ApiResult { Errors = [Refusal], Fields = new Dictionary<string, IReadOnlyList<string>> { ["deliveryDate"] = [Refusal] } };
                    return Task.FromResult<object>(ApiResult<OrderOperationResult>.Failed(refused));
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        public List<DateOnly?> Sent { get; } = [];

        public string Refusal { get; init; } = "Kaydedilemedi.";

        public DateOnly? Stored { get; init; } = Today.AddDays(2);

        public async Task OpenAsync()
        {
            if (form == Form.New)
            {
                root = await Screen.ShowAsync<NewOrderPage>([]);
                await Screen.RunAsync(() => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Depo));
                return;
            }

            var order = new OrderDetail(
                new OrderListItem(Guid.NewGuid(), "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Depo, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", default, null, false, true, 1, null)
                {
                    Version = [7], DeliveryDate = Stored,
                },
                []);
            root = await Screen.ShowAsync<MudDialogProvider>([]);
            await (form == Form.Edit ? ShowAsync<EditOrderDialog>(order) : ShowAsync<ConvertOrderDialog>(order));
        }

        private Task ShowAsync<T>(OrderDetail order) where T : IComponent =>
            Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<T>("Pencere", new DialogParameters { ["Order"] = order }));

        public Task SendAsync() => Screen.ClickAsync(form switch { Form.New => "Siparişi kaydet", Form.Convert => "Siparişe dönüştür", _ => "Kaydet" });

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
