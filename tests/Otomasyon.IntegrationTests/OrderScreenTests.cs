using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>What the order screens decide without a server (T2-03): the address states, the quantity dialog's form and the history's words.</summary>
public sealed class OrderScreenTests
{
    private static OrderLine Line(decimal quantity, decimal delivered = 0, decimal held = 0, decimal allocated = 0, decimal waiting = 0, decimal free = 0) =>
        new(Guid.NewGuid(), "R-1", "6204 ZZ", Guid.NewGuid(), "Adet", held + delivered, delivered, 0, held, null, null)
        {
            Quantity = quantity, Allocated = allocated, Waiting = waiting, Free = free,
        };

    private static OrderDetail Order(params OrderLine[] lines) => new(
        new OrderListItem(Guid.NewGuid(), "MS-000001", CustomerOrderType.Order, DocumentKind.CustomerOrder, Guid.NewGuid(), "M", Guid.NewGuid(), "C", "Cari",
            DateTimeOffset.UnixEpoch, null, false, true, lines.Length, null) { Version = [1, 2] }, lines);

    [Fact]
    public void Every_state_has_an_address_and_the_query_names_the_type()
    {
        Assert.All(Enum.GetValues<OrderState>(), state => Assert.Equal(state, OrderStates.FromAddress(OrderStates.AddressName(state))));
        Assert.Null(OrderStates.FromAddress("yok"));
        Assert.Equal("state=arrived&skip=0&take=50&type=Order", new OrderListQuery(OrderState.Arrived, Type: CustomerOrderType.Order).ToQueryString());
    }

    [Fact]
    public void The_screen_keeps_its_favorite_key_and_covers_the_old_and_the_new_addresses()
    {
        var screen = ScreenCatalog.All.Single(s => s.Key == "ayrilanlar");

        Assert.Equal((OrderScreen.Title, "/siparisler"), (screen.Title, screen.Route));
    }

    [Fact]
    public void Only_changed_quantities_go_and_goods_in_Ayrilanlar_go_back_as_far_as_the_quantity_needs()
    {
        var (untouched, more, less, below) = (Line(5), Line(5, held: 3), Line(8, delivered: 1, held: 4, allocated: 2), Line(4, delivered: 3, held: 1));
        var shelf = new BinInfo(Guid.NewGuid(), Guid.NewGuid(), "M", BinKind.Shelf, "A-01", null, true, true);
        List<OrderQuantityRow> rows = [new(untouched), new(more) { Quantity = 9 }, new(less) { Quantity = 2, ToBin = shelf }, new(below) { Quantity = 1 }];

        var request = OrderQuantityRow.Request(Order(untouched, more, less, below), rows);

        Assert.Equal([1, 2], request.Version);
        Assert.Equal([(more.ProductId, 9m), (less.ProductId, 2m), (below.ProductId, 1m)], request.Lines.Select(l => (l.ProductId, l.Quantity)));
        // 1 delivered and 4 held against 2 wanted: three go back. Below the delivered only what lies there can.
        Assert.Equal([new ReturnLine(less.ProductId, 3, shelf.Id), new ReturnLine(below.ProductId, 1)], request.Returns);
        Assert.Empty(OrderQuantityRow.Request(Order(more), [new(more) { Quantity = null }]).Lines);
    }

    [Fact]
    public void The_strip_names_only_products_that_wait_and_are_there()
    {
        var order = Order(Line(5, waiting: 3, free: 10), Line(5, waiting: 2), Line(5, free: 4));

        Assert.Equal("6204 ZZ (3 bekliyor, 10 serbest)", OrderScreen.ArrivedText(order));
        Assert.Empty(OrderScreen.Arrived(order with { Header = order.Header with { IsOpen = false } }));
    }

    [Theory]
    [InlineData(OrderEventKind.QuantityChanged, 8, 6, null, "6204 ZZ: miktar 8 → 6")]
    [InlineData(OrderEventKind.Allocated, 0, 5, null, "6204 ZZ: tahsis edildi: 0 → 5")]
    [InlineData(OrderEventKind.AllocationTrimmed, 5, 2, "Fire", "6204 ZZ: tahsis stok hareketiyle azaldı: 5 → 2 · Fire")]
    public void The_history_says_what_happened_to_which_product(OrderEventKind kind, int previous, int quantity, string? note, string expected) =>
        Assert.Equal(expected, OrderScreen.HistoryText(new OrderHistoryEntry(kind, DateTimeOffset.UnixEpoch, null, Guid.NewGuid(), "R-1", "6204 ZZ", previous, quantity, null, note)));

    [Fact]
    public void An_agreed_price_names_its_unit_and_goes_only_with_the_permission()
    {
        Assert.Equal("120,00 TL / Koli", OrderScreen.PriceText(Line(1) with { UnitPrice = 120, Currency = "TRY", PriceUnitName = "Koli" }));
        Assert.Equal("7,50 EUR / Adet", OrderScreen.PriceText(Line(1) with { UnitPrice = 7.5m, Currency = "EUR" }));
        Assert.Empty(OrderScreen.PriceText(Line(1)));

        var line = new OperationLineModel { Quantity = 2, UnitPrice = 10, Currency = "EUR", Rate = 48 };
        Assert.Equal((10m, "EUR", 48m), (line.ToOrderLine(true).UnitPrice, line.ToOrderLine(true).Currency, line.ToOrderLine(true).Rate));
        Assert.Equal((null, null, null), (line.ToOrderLine(false).UnitPrice, line.ToOrderLine(false).Currency, line.ToOrderLine(false).Rate));
    }

    [Fact]
    public void A_documents_state_is_told_by_what_it_needs_first()
    {
        var open = Order(Line(1)).Header;

        Assert.Equal(["Açık", "Teslim tarihi geçti", "Süresi geçti", "Kapandı", "İptal edildi"],
            new[] { open, open with { IsOverdue = true }, open with { IsExpired = true }, open with { IsOpen = false }, open with { IsOpen = false, CancelledAt = DateTimeOffset.UnixEpoch } }
                .Select(OrderTexts.State));
        Assert.Equal("Teslim tarihi geçti · 2 gün", OrderScreen.OverdueFor(new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 22)));
    }
}
