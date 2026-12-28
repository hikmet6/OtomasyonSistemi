using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Search;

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
        List<OrderQuantityRow> rows = [new(untouched), new(more) { Quantity = 9 }, new(less) { Quantity = 2, ToBin = shelf }, new(below) { Quantity = 3 }];

        var request = OrderQuantityRow.Request(Order(untouched, more, less, below), rows);

        Assert.Equal([1, 2], request.Version);
        Assert.Equal([(more.ProductId, 9m), (less.ProductId, 2m), (below.ProductId, 3m)], request.Lines.Select(l => (l.ProductId, l.Quantity)));
        // 1 delivered and 4 held against 2 wanted: three go back. Down to the delivered: all that lies there.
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
    [InlineData(OrderEventKind.AllocationReleased, 5, 3, null, "6204 ZZ: tahsis bırakıldı: 5 → 3")]
    [InlineData(OrderEventKind.AllocationReleased, 5, 3, "Mal bu sipariş için raftan alındı", "6204 ZZ: tahsis düştü: 5 → 3 · Mal bu sipariş için raftan alındı")]
    [InlineData(OrderEventKind.AllocationTrimmed, 5, 2, "Fire", "6204 ZZ: tahsis stok hareketiyle azaldı: 5 → 2 · Fire")]
    [InlineData(OrderEventKind.Requested, null, 3, "TR-000001", "6204 ZZ: depodan istendi: 3 · TR-000001")]
    [InlineData(OrderEventKind.Arrived, null, 2, "TR-000001", "6204 ZZ: depodan geldi: 2 · TR-000001")]
    [InlineData(OrderEventKind.RequestReleased, null, 1, "TR-000001 · Geri çekildi", "6204 ZZ: depodan gelmeyecek: 1 · TR-000001 · Geri çekildi")]
    public void The_history_says_what_happened_to_which_product(OrderEventKind kind, int? previous, int quantity, string? note, string expected) =>
        Assert.Equal(expected, OrderScreen.HistoryText(new OrderHistoryEntry(kind, DateTimeOffset.UnixEpoch, null, Guid.NewGuid(), "R-1", "6204 ZZ", previous, quantity, null, note)));

    [Fact]
    public void A_quantity_box_says_what_is_wrong_with_it_and_an_empty_one_is_not_passed_over()
    {
        var row = new OrderQuantityRow(Line(8, delivered: 1));
        string? Problem(decimal? quantity, bool mayRaise = true, bool mayLower = true)
        {
            row.Quantity = quantity;
            return row.Problem(mayRaise, mayLower);
        }

        Assert.Equal("Miktar yazın; en az 1 (teslim edilen).", Problem(null));
        Assert.Equal("En az 1: teslim edilen miktar", row.Help);
        Assert.Equal(OrderQuantityRow.NegativeMessage, Problem(-1));
        Assert.Equal(OrderTexts.BelowDelivered("1"), Problem(0));
        var untouched = new OrderQuantityRow(Line(8)) { Quantity = null };
        Assert.Equal((OrderQuantityRow.EmptyMessage, OrderQuantityRow.RemoveHelp), (untouched.Problem(true, true), untouched.Help));
        untouched.Quantity = 0;
        Assert.Null(untouched.Problem(true, true));
        Assert.Null(Problem(8, mayRaise: false, mayLower: false));
        Assert.Null(Problem(12, mayLower: false));
        Assert.Null(Problem(3, mayRaise: false));
        Assert.Equal(OrderTexts.RaiseForbidden, Problem(12, mayRaise: false));
        Assert.Equal(OrderTexts.LowerForbidden, Problem(1, mayLower: false)); // the first digit of 12
    }

    [Fact]
    public void A_quantity_box_does_not_go_below_what_is_delivered_nor_ask_for_a_shelf_then()
    {
        // Polish round, P-6: 3 delivered and 2 in Ayrılanlar of 8 wanted.
        var row = new OrderQuantityRow(Line(8, delivered: 3, held: 2)) { Quantity = 2 };

        Assert.Equal("3 teslim edildi; miktar bunun altına inemez.", row.Problem(mayRaise: true, mayLower: true));
        Assert.Equal(OrderTexts.LowerForbidden, row.Problem(mayRaise: true, mayLower: false));
        Assert.Equal(0, row.Return);
        row.Quantity = -1;
        Assert.Equal(0, row.Return);

        row.Quantity = 3;
        Assert.Null(row.Problem(mayRaise: true, mayLower: true));
        Assert.Equal(2, row.Return);
    }

    [Fact]
    public void Adding_a_product_says_what_the_document_already_wants_of_it()
    {
        // Polish round, N-1: after a lost answer the same lines could be added twice unseen.
        var (wanted, taken) = (Line(2.5m), Line(0));
        var order = Order(wanted, taken);

        Assert.Equal("Siparişte zaten 2,5 Adet var; bu miktar üstüne eklenir.", OrderScreen.AlreadyWanted(order, wanted.ProductId));
        Assert.Null(OrderScreen.AlreadyWanted(order, taken.ProductId));
        Assert.Null(OrderScreen.AlreadyWanted(order, Guid.NewGuid()));
        Assert.Null(OrderScreen.AlreadyWanted(order, null));

        // An Ayırma keeps no quantity of its own: what lies in Ayrılanlar for it.
        var held = Line(0, held: 4) with { Quantity = null };
        var reservation = Order(held) with { Header = order.Header with { Type = CustomerOrderType.Reservation } };
        Assert.Equal("Ayırmada zaten 4 Adet var; bu miktar üstüne eklenir.", OrderScreen.AlreadyWanted(reservation, held.ProductId));
    }

    [Theory]
    [InlineData(null, Color.Default)]
    [InlineData(0, Color.Default)]
    [InlineData(1, Color.Error)]
    public void A_counter_is_coloured_only_when_it_counts_something(int? count, Color expected) =>
        Assert.Equal(expected, OrderScreen.CounterColor(count, Color.Error));

    [Fact]
    public void An_order_changed_meanwhile_is_reopened_by_a_dialog()
    {
        var changed = new ApiResult { Errors = ["x"], Fields = new Dictionary<string, IReadOnlyList<string>> { ["version"] = ["Sipariş değişti, yenileyin."] } };
        var other = new ApiResult { Errors = ["Kapandı"], Fields = new Dictionary<string, IReadOnlyList<string>> { ["reservation"] = ["Kapandı"] } };

        Assert.Equal((true, false), (OrderScreen.IsChanged(changed), OrderScreen.IsChanged(other)));
        Assert.Equal([OrderScreen.ReopenMessage], OperationTexts.OtherErrors(OrderScreen.ForDialog(changed), []));
        Assert.Same(other, OrderScreen.ForDialog(other));
    }

    [Fact]
    public void Lines_typed_for_an_order_changed_meanwhile_go_with_what_is_read_again()
    {
        var shown = Order(Line(1));
        var fresh = shown with { Header = shown.Header with { Version = [9] } };

        Assert.Equal((fresh, OrderScreen.ResendMessage), After(shown, ApiResult<OrderDetail>.Success(fresh)));

        // A reservation someone turned into an order: the same lines, without their shelves.
        var reservation = shown with { Header = shown.Header with { Type = CustomerOrderType.Reservation } };
        Assert.Equal((fresh, OrderScreen.ConvertedMessage), After(reservation, ApiResult<OrderDetail>.Success(fresh)));

        var closed = fresh with { Header = fresh.Header with { IsOpen = false } };
        Assert.Equal((closed, OrderScreen.ClosedMeanwhileMessage), After(shown, ApiResult<OrderDetail>.Success(closed)));

        // Not read: the old version stays, so the next send is refused and read again.
        Assert.Equal((shown, OrderScreen.NotReadMessage), After(shown, ApiResult<OrderDetail>.Failed(["Sunucu yok."])));

        static (OrderDetail, string) After(OrderDetail before, ApiResult<OrderDetail> read)
        {
            var (order, failure) = OrderScreen.AfterChange(before, read);
            return (order, failure.Errors[0]);
        }
    }

    [Fact]
    public void Other_locations_are_named_whenever_nothing_here_can_be_sold()
    {
        var (here, there, empty) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        BranchStockLevels Level(Guid branch, decimal available, decimal allocated = 0) => new(branch, available, 0, 0, 0, 0, 0, []) { Allocated = allocated };
        ProductStockLevels Levels(params BranchStockLevels[] branches) => new(Guid.NewGuid(), branches);
        List<Guid> Others(ProductStockLevels levels) => [.. OperationTexts.OtherLocations(levels, here).Select(b => b.BranchId)];

        Assert.Equal([there], Others(Levels(Level(there, 4), Level(empty, 0))));
        Assert.Equal([there], Others(Levels(Level(here, 0, 5), Level(there, 4), Level(empty, 0, 2))));
        Assert.Empty(Others(Levels(Level(here, 1), Level(there, 4))));
    }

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

    [Fact]
    public void Available_stock_says_what_is_allocated_and_what_stands_in_Gelenler_apart()
    {
        Assert.Equal("7 adet", SearchNames.AvailableText(7, 0, 0, "adet"));
        Assert.Equal("0 adet · tahsisli 5", SearchNames.AvailableText(0, 5, 0, "adet"));
        Assert.Equal("7 adet · tahsisli 5 · Gelenler'de 3", SearchNames.AvailableText(7, 5, 3, "adet"));
        Assert.Equal("Ayırma", SearchNames.DocumentText(new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())));
        Assert.Equal("Müşteri siparişi · MS-000001", SearchNames.DocumentText(new DocumentRef(DocumentKind.CustomerOrder, Guid.NewGuid()), "MS-000001"));
        Assert.Empty(SearchNames.DocumentText(DocumentRef.None, "MS-000001"));
    }

    [Fact]
    public void Going_past_the_allocation_is_only_for_the_very_form_that_was_refused_and_a_lost_answer_keeps_it()
    {
        var refusal = new ApiResult { Errors = ["tahsisli"], Orders = [new AllocatedOrder(Guid.NewGuid(), "MS-000001", 5)] };
        var lost = new ApiResult { Errors = ["bağlantı"], NoAnswer = true };
        var (form, changed) = (Sale(3), Sale(4));
        var past = new AllocationOverride();

        Assert.False(past.For(form, pressed: false));
        Assert.False(past.For(form, pressed: true)); // nothing was refused yet
        past.Refused(form, refusal);
        Assert.False(past.For(changed, pressed: true)); // the orders confirmed were another form's
        Assert.True(past.For(form, pressed: true));

        // The answer was lost: "Kaydet" sends the same body under the same key, not a second sale.
        past.Refused(form, lost);
        Assert.True(past.For(form, pressed: false));

        past.Refused(form, new ApiResult { Errors = ["yetki"], Forbidden = true });
        Assert.False(past.For(form, pressed: false));

        past.Refused(form, refusal);
        Assert.True(past.For(form, pressed: true));
        past.Succeeded();
        Assert.False(past.For(form, pressed: false));

        Assert.Contains("MS-000001 (5)", OperationTexts.OverrideQuestion(refusal));

        static StockOperationRequest Sale(decimal quantity) => new(null, [new OperationLine(Guid.Empty, quantity)], Guid.Empty);
    }
}
