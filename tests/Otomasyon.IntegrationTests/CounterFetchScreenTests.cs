using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>"Depodan getir" at the counter (T2-08, 08b): the page itself and the places that lead to it, drawn whole; their clients answer from here.</summary>
public sealed class CounterFetchScreenTests
{
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Belt = Guid.NewGuid();
    private static readonly Guid Grease = Guid.NewGuid();

    /// <summary>A box of ten bearings.</summary>
    private static readonly Guid Box = Guid.NewGuid();
    private static readonly PartyListItem Retail = Customer("Perakende");
    private static readonly PartyListItem Ayse = Customer("Ayşe Makina");
    private static readonly string[] Seller = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.StockExitSell, InventoryPermissions.StockExitWaste];
    private static readonly string Filled = $"depodan-getir?gonderen={Depot}&urun={Bearing}&miktar=3&musteri={Ayse.Id}";

    private static ApiResult Unanswered => new() { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    private static PartyListItem Customer(string title) => new(Guid.NewGuid(), "C-" + title[..1], title, PartyKind.Company, true, false, true);

    private static ProductStockForm Form(Guid product) =>
        new(product, product == Bearing ? "RLM-1" : "KYS-1", product == Bearing ? "6205" : "SPB 2000", true, Guid.NewGuid(), "Adet", false,
            product == Bearing ? [new ProductFormUnit(Box, "Kutu", 10)] : [], true, false);

    /// <summary>F-1: filled by the page that led here, the form needs one press; the order is urgent and all of it comes from the depot.</summary>
    [Fact]
    public async Task The_form_comes_filled_and_one_press_asks_the_depot()
    {
        await using var place = new Place();
        await place.ShowAsync<CounterFetchPage>(Filled);
        Assert.Contains("Depo lokasyonunda satılabilir: 9 Adet", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync("Depodan iste");

        var sent = Assert.Single(place.Sent);
        Assert.Equal(
            (Shop, Ayse.Id, CustomerOrderType.Order, OrderPriority.Urgent, (Guid?)Depot),
            (sent.BranchId, sent.PartyId, sent.Type, sent.Priority, sent.SourceBranchId));
        Assert.Equal((Bearing, 3m, (decimal?)null), (Assert.Single(sent.Lines).ProductId, sent.Lines[0].Quantity, sent.Lines[0].UnitPrice));
        Assert.Equal($"https://localhost/siparisler/{place.Order}", place.Screen.Service<NavigationManager>().Uri);
        Assert.Equal("MS-000042 açıldı; mal DEPO lokasyonundan istendi: TR-000007.", Assert.Single(place.Said));
    }

    /// <summary>Whoever does not give a name is "Perakende", by one touch; without that card there is no button.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_customer_nobody_asks_is_one_touch(bool there)
    {
        await using var place = new Place { RetailIsThere = there };
        await place.ShowAsync<CounterFetchPage>($"depodan-getir?gonderen={Depot}&urun={Bearing}&miktar=3");
        Assert.Equal(there ? 1 : 0, place.Screen.Buttons("Perakende").Count);
        if (!there)
        {
            return;
        }

        await place.Screen.ClickAsync("Perakende");
        Assert.Empty(place.Screen.Buttons("Perakende"));
        await place.Screen.ClickAsync("Depodan iste");

        Assert.Equal(Retail.Id, Assert.Single(place.Sent).PartyId);
    }

    /// <summary>Of several other locations the only one that has the goods is chosen, until the user chooses; of two that have them, none.</summary>
    [Fact]
    public async Task The_only_location_that_has_the_goods_is_the_sender()
    {
        await using var place = new Place { Seen = [.. Place.Two, new(Branch, "SUBE", "Şube", false, 1, 1)] };
        await place.ShowAsync<CounterFetchPage>("depodan-getir");
        Assert.Null(place.Sender.GetState(p => p.Value));

        await place.ChooseAsync(0, Bearing);
        Assert.Equal(Depot, place.Sender.GetState(p => p.Value));
        Assert.Equal([Depot, Branch], place.Screen.Parts<MudSelectItem<Guid?>>().Select(i => i.Value).Where(v => v is not null && v != Shop && v != Box).Distinct().Select(v => v!.Value));

        place.Free[(Branch, Belt)] = 4;
        await place.ChooseAsync(0, Belt);
        Assert.Null(place.Sender.GetState(p => p.Value));
        Assert.Contains("Depo: 9 Adet · Şube: 4 Adet", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.RunAsync(() => place.Sender.ValueChanged.InvokeAsync(Branch));
        await place.ChooseAsync(0, Bearing);
        Assert.Equal(Branch, place.Sender.GetState(p => p.Value));
        Assert.Contains("Şube lokasyonunda satılabilir: 0 Adet", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Several rows: the only one that has goods for all of them, else the only one that has any, else nobody. A row that goes asks
    /// again, except after the user named a sender.
    /// </summary>
    [Fact]
    public async Task The_sender_is_the_one_that_has_every_line()
    {
        await using var place = new Place { Seen = [.. Place.Two, new(Branch, "SUBE", "Şube", false, 1, 1)] };
        place.Free[(Branch, Belt)] = 4;
        await place.ShowAsync<CounterFetchPage>("depodan-getir");
        await place.ChooseAsync(0, Bearing);
        await place.Screen.ClickAsync("Satır ekle");
        await place.ChooseAsync(1, Belt);
        Assert.Equal(Depot, place.Sender.GetState(p => p.Value));

        await place.Screen.ClickAsync("Satırı sil");
        Assert.Null(place.Sender.GetState(p => p.Value));

        place.Free[(Depot, Belt)] = 0;
        await place.ChooseAsync(0, Belt);
        await place.Screen.ClickAsync("Satır ekle");
        await place.ChooseAsync(1, Grease);
        Assert.Equal(Branch, place.Sender.GetState(p => p.Value));
        await place.Screen.RunAsync(() => place.Screen.Parts<ProductPicker>()[0].ValueChanged.InvokeAsync(null));
        Assert.Null(place.Sender.GetState(p => p.Value));

        await place.ChooseAsync(0, Belt);
        await place.ChooseAsync(1, Bearing);
        Assert.Null(place.Sender.GetState(p => p.Value));
        await place.Screen.RunAsync(() => place.Sender.ValueChanged.InvokeAsync(Depot));
        await place.Screen.ClickAsync("Satırı sil", first: false);
        Assert.Equal(Depot, place.Sender.GetState(p => p.Value));
    }

    /// <summary>Nobody has it: no sender is chosen, and sent all the same the server is told so instead of opening an order that waits.</summary>
    [Fact]
    public async Task Without_a_sender_the_request_says_so()
    {
        await using var place = new Place();
        place.Free[(Depot, Bearing)] = 0;
        await place.ShowAsync<CounterFetchPage>("depodan-getir");
        await place.ChooseAsync(0, Bearing);
        Assert.Null(place.Sender.GetState(p => p.Value));
        await place.Screen.TypeAsync("Miktar", "1");
        await place.Screen.ClickAsync("Depodan iste");

        Assert.Equal(Guid.Empty, Assert.Single(place.Sent).SourceBranchId);
    }

    /// <summary>The product of the address is not read: its row says why it is empty, until a product is chosen there.</summary>
    [Fact]
    public async Task The_product_of_the_address_that_could_not_be_read_says_so()
    {
        await using var place = new Place { CardFails = true };
        await place.ShowAsync<CounterFetchPage>(Filled);
        Assert.Contains("Kart okunamadı.", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.ChooseAsync(0, Belt);
        await place.Screen.RunAsync(() => place.Screen.Parts<ProductPicker>()[0].ValueChanged.InvokeAsync(null));
        Assert.DoesNotContain("Kart okunamadı.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>An address may be old: only an active customer comes from it.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task The_customer_of_the_address_may_be_sold_to(bool isCustomer, bool isActive, bool chosen)
    {
        await using var place = new Place { AyseIs = (isCustomer, isActive) };
        await place.ShowAsync<CounterFetchPage>(Filled);

        Assert.Equal(chosen ? Ayse.Id : null, place.Screen.Parts<PartyPicker>().Single().Value?.Id);
    }

    /// <summary>What the sender has is counted in the base unit, whatever unit is typed in.</summary>
    [Fact]
    public async Task Too_much_is_counted_in_the_base_unit()
    {
        await using var place = new Place();
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.TypeAsync("Miktar", "1");
        Assert.DoesNotContain("fazlası istenmez", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.RunAsync(() => place.Screen.Parts<QuantityField>().Single().UnitIdChanged.InvokeAsync(Box));

        Assert.Contains("Depo lokasyonunda satılabilir 9 Adet var; fazlası istenmez.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>Another product has its own units, and its price was not agreed.</summary>
    [Fact]
    public async Task Another_product_starts_without_unit_and_price()
    {
        await using var place = new Place([.. Seller, InventoryPermissions.PriceView]);
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.TypeAsync("Fiyat", "12,5");
        await place.Screen.RunAsync(() => place.Screen.Parts<QuantityField>().Single().UnitIdChanged.InvokeAsync(Box));
        await place.ChooseAsync(0, Belt);
        await place.Screen.ClickAsync("Depodan iste");

        var line = Assert.Single(Assert.Single(place.Sent).Lines);
        Assert.Equal((Belt, (Guid?)null, (decimal?)null), (line.ProductId, line.UnitId, line.UnitPrice));
    }

    /// <summary>The goods come to where the user works; that location is not offered as the sender, even when the address names it.</summary>
    [Fact]
    public async Task The_shop_does_not_send_to_itself()
    {
        await using var place = new Place { Seen = [new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Depot, "DEPO", "Depo", true, 1, 1)] };
        place.Free[(Shop, Bearing)] = 1;
        await place.ShowAsync<CounterFetchPage>($"depodan-getir?gonderen={Shop}&urun={Bearing}&miktar=3");
        await place.Screen.RunAsync(() => place.Location.ValueChanged.InvokeAsync(Shop));
        Assert.Equal(Depot, place.Sender.GetState(p => p.Value));

        await place.Screen.RunAsync(() => place.Location.ValueChanged.InvokeAsync(Depot));
        Assert.Equal(Shop, place.Sender.GetState(p => p.Value));
    }

    /// <summary>
    /// The location chosen is no sender any more at once, before its shelves are there: a request sent just then names nobody rather than the
    /// location itself, and why it was refused stays on the screen, whether the shelves or the refusal comes first. The first location chosen is no
    /// exception.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task The_location_just_chosen_is_not_asked_for_its_own_goods(bool shelvesFirst, bool first)
    {
        var (shelves, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        await using var place = new Place
        {
            Seen = [new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Depot, "DEPO", "Depo", true, 1, 1)],
            Answer = new() { Errors = ["Gönderen olmaz."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["sourceBranchId"] = ["Gönderen olmaz."] } },
        };
        place.Free[(Shop, Bearing)] = 0;
        await place.ShowAsync<CounterFetchPage>(Filled);
        if (!first)
        {
            await place.Screen.RunAsync(() => place.Location.ValueChanged.InvokeAsync(Shop));
        }

        Assert.Equal((first ? null : Shop, Depot), (place.Location.GetState(p => p.Value), place.Sender.GetState(p => p.Value)!.Value));

        (place.Shelves, place.SendGate) = (shelves.Task, answer.Task);
        var choosing = place.Screen.RunAsync(() => place.Location.ValueChanged.InvokeAsync(Depot));
        var sending = place.Screen.ClickAsync("Depodan iste");
        (shelvesFirst ? shelves : answer).SetResult();
        await (shelvesFirst ? choosing : sending);
        (shelvesFirst ? answer : shelves).SetResult();
        await Task.WhenAll(choosing, sending);

        var sent = Assert.Single(place.Sent);
        Assert.Equal((Depot, (Guid?)Guid.Empty), (sent.BranchId, sent.SourceBranchId));
        Assert.Contains("Gönderen olmaz.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>More than the depot has is said before it is sent, the lines of one product together; the server decides.</summary>
    [Fact]
    public async Task More_than_the_depot_has_is_said_before_sending()
    {
        const string said = "Depo lokasyonunda satılabilir 9 Adet var; fazlası istenmez.";
        await using var place = new Place();
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.TypeAsync("Miktar", "10");
        Assert.Contains(said, await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Miktar", "9");
        Assert.DoesNotContain(said, await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync("Satır ekle");
        await place.ChooseAsync(1, Bearing);
        await place.Screen.TypeAsync("Miktar", "1", nth: 1);
        Assert.Contains(said, await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync("Depodan iste");
        Assert.Single(place.Sent);
    }

    /// <summary>Goods the depot sold meanwhile are gone from the page by themselves; a sender chosen before stays.</summary>
    [Fact]
    public async Task The_depots_stock_is_live()
    {
        await using var place = new Place();
        await place.ShowAsync<CounterFetchPage>(Filled);

        place.Free[(Depot, Bearing)] = 2;
        place.Live.Send(new LiveSignal(LiveTopic.Stock, [Bearing], [], [Depot]));

        await place.UntilAsync(async () => (await place.HtmlAsync()).Contains("Depo lokasyonunda satılabilir: 2 Adet", StringComparison.Ordinal));
        Assert.Contains("Depo lokasyonunda satılabilir 2 Adet var; fazlası istenmez.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(Depot, place.Sender.GetState(p => p.Value));
    }

    /// <summary>A product emptied while the live read is at the rows before it: the read goes on without it, and the page is drawn.</summary>
    [Fact]
    public async Task A_product_emptied_during_a_live_read_does_not_stop_it()
    {
        await using var place = new Place();
        await place.ShowAsync<CounterFetchPage>("depodan-getir");
        await place.ChooseAsync(0, Bearing);
        await place.Screen.ClickAsync("Satır ekle");
        await place.ChooseAsync(1, Belt);
        await place.Screen.ClickAsync("Satır ekle");
        await place.ChooseAsync(2, Belt);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        (place.StockGate, place.Free[(Depot, Belt)]) = (gate.Task, 2);
        var reads = place.StockReads;
        place.Live.Send(new LiveSignal(LiveTopic.Stock, [Bearing, Belt], [], [Depot]));
        await place.UntilAsync(() => Task.FromResult(place.StockReads == reads + 1));
        await place.Screen.RunAsync(() => place.Screen.Parts<ProductPicker>()[1].ValueChanged.InvokeAsync(null));
        gate.SetResult();

        await place.UntilAsync(async () => (await place.HtmlAsync()).Contains("Depo lokasyonunda satılabilir: 2 ", StringComparison.Ordinal));
        Assert.Equal(reads + 2, place.StockReads);
    }

    /// <summary>The quantity of the address belongs to its product: it is there with it, not once its stock was read, when the row may hold another.</summary>
    [Fact]
    public async Task The_quantity_of_the_address_comes_with_its_product()
    {
        await using var place = new Place();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        place.StockGate = gate.Task;
        var showing = place.ShowAsync<CounterFetchPage>(Filled);
        await place.UntilAsync(() => Task.FromResult(place.StockReads == 1));
        await place.Screen.TypeAsync("Miktar", string.Empty);
        place.StockGate = Task.CompletedTask;
        await place.ChooseAsync(0, Belt);
        gate.SetResult();
        await showing;

        Assert.Null(place.Screen.Parts<QuantityField>()[0].Quantity);
    }

    /// <summary>An answer nobody could read: the request waits here to be sent again, so the page is not to be loaded anew.</summary>
    [Fact]
    public async Task An_unreadable_answer_does_not_send_the_user_away_from_the_kept_request()
    {
        await using var place = new Place { Answer = await ApiHttpTests.AnsweredAsync(System.Net.HttpStatusCode.OK, "<html>Misafir ağı</html>") };
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.ClickAsync("Depodan iste");

        var html = await place.HtmlAsync();
        Assert.Contains($"Sunucudan okunabilir bir yanıt gelmedi. {TransferTexts.Lost}", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Sayfayı yenileyin", html, StringComparison.Ordinal);
    }

    /// <summary>F-9: after a lost answer the very same request goes again; until then nothing of it can be changed.</summary>
    [Fact]
    public async Task A_lost_answer_is_asked_again_with_the_same_request()
    {
        await using var place = new Place { Answer = Unanswered };
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.ClickAsync("Depodan iste");

        Assert.True(place.Sender.Disabled);
        Assert.True(place.Screen.Parts<PartyPicker>().Single().Disabled);
        var html = await place.HtmlAsync();
        Assert.Contains(TransferTexts.Lost, html[html.IndexOf("role=\"status\"", StringComparison.Ordinal)..], StringComparison.Ordinal);
        place.Answer = null;
        await place.Screen.ClickAsync("Yeniden gönder");

        Assert.Equal(2, place.Sent.Count);
        Assert.Same(place.Sent[0], place.Sent[1]);
        Assert.EndsWith($"/siparisler/{place.Order}", place.Screen.Service<NavigationManager>().Uri, StringComparison.Ordinal);
        await place.Screen.LeaveAsync<CounterFetchPage>();
        Assert.Equal("MS-000042 açıldı; mal DEPO lokasyonundan istendi: TR-000007.", Assert.Single(place.Said));
    }

    /// <summary>The lost request may have taken the goods itself: what the sender still has says nothing about it.</summary>
    [Fact]
    public async Task A_held_form_says_nothing_of_the_senders_stock()
    {
        await using var place = new Place { Answer = Unanswered };
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.ClickAsync("Depodan iste");
        place.Free[(Depot, Bearing)] = 1;
        place.Live.Send(new LiveSignal(LiveTopic.Stock, [Bearing], [], [Depot]));
        await place.UntilAsync(() => Task.FromResult(place.StockReads > 1));

        var html = await place.HtmlAsync();
        Assert.DoesNotContain("satılabilir", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fazlası istenmez", html, StringComparison.Ordinal);
        await place.Screen.ClickAsync("Formu değiştir");
        Assert.Contains("Depo lokasyonunda satılabilir: 1 Adet", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Stock that is read while the form is held changes neither the sender it shows nor the one it sent; freed, by a refusal or by
    /// giving up, the form suggests again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_held_form_keeps_its_sender(bool refused)
    {
        await using var place = new Place { Seen = [.. Place.Two, new(Branch, "SUBE", "Şube", false, 1, 1)], Answer = Unanswered };
        await place.ShowAsync<CounterFetchPage>("depodan-getir");
        await place.ChooseAsync(0, Bearing);
        await place.Screen.TypeAsync("Miktar", "1");
        await place.Screen.ClickAsync("Satır ekle");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        place.StockGate = gate.Task;
        (place.Free[(Branch, Bearing)], place.Free[(Branch, Belt)], place.Free[(Depot, Belt)]) = (4, 4, 0);
        var reading = place.ChooseAsync(1, Belt);
        await place.Screen.ClickAsync("Depodan iste");
        gate.SetResult();
        await reading;
        Assert.Equal((Depot, (Guid?)Depot), (place.Sender.GetState(p => p.Value)!.Value, place.Sent[0].SourceBranchId));

        // The bearing is read again too: the branch has both, the depot one of them.
        var reads = place.StockReads;
        place.Live.Send(new LiveSignal(LiveTopic.Stock, [Bearing], [], [Branch]));
        await place.UntilAsync(() => Task.FromResult(place.StockReads >= reads + 2));
        Assert.Equal(Depot, place.Sender.GetState(p => p.Value));
        if (refused)
        {
            place.Answer = new() { Errors = ["Sipariş açılamadı."] };
            await place.Screen.ClickAsync("Yeniden gönder");
            Assert.Same(place.Sent[0], place.Sent[1]);
        }
        else
        {
            await place.Screen.ClickAsync("Formu değiştir");
        }

        Assert.Equal(Branch, place.Sender.GetState(p => p.Value));
    }

    /// <summary>The server's word about the sender goes when another one is suggested; what it said of the rest of the form stays.</summary>
    [Fact]
    public async Task A_new_suggestion_takes_the_senders_error_away()
    {
        await using var place = new Place
        {
            Answer = new()
            {
                Errors = ["Gönderen yok.", "Müşteri pasif."],
                Fields = new Dictionary<string, IReadOnlyList<string>> { ["sourceBranchId"] = ["Gönderen yok."], ["partyId"] = ["Müşteri pasif."] },
            },
        };
        place.Free[(Depot, Bearing)] = 0;
        await place.ShowAsync<CounterFetchPage>("depodan-getir");
        await place.ChooseAsync(0, Bearing);
        await place.Screen.ClickAsync("Depodan iste");
        Assert.Equal("Gönderen yok.", place.Sender.GetState(p => p.ErrorText));

        await place.ChooseAsync(0, Belt);

        Assert.Equal(Depot, place.Sender.GetState(p => p.Value));
        Assert.Null(place.Sender.GetState(p => p.ErrorText));
        var html = await place.HtmlAsync();
        Assert.DoesNotContain("Gönderen yok.", html, StringComparison.Ordinal);
        Assert.Contains("Müşteri pasif.", html, StringComparison.Ordinal);
    }

    /// <summary>Left with a lost answer on the screen, the page says once where to look.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Left_with_a_lost_answer_the_page_says_where_to_look(bool givenUp)
    {
        await using var place = new Place { Answer = Unanswered };
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.ClickAsync("Depodan iste");
        if (givenUp)
        {
            await place.Screen.ClickAsync("Formu değiştir");
        }

        await place.Screen.LeaveAsync<CounterFetchPage>();

        Assert.Equal(givenUp ? [] : [OrderScreen.LostCounterFetch], place.Said);
    }

    /// <summary>Given up instead, the page says where to look, and the same goods are not asked for again by one more press.</summary>
    [Fact]
    public async Task A_lost_request_that_is_given_up_leaves_no_quantity_and_says_where_to_look()
    {
        await using var place = new Place { Answer = Unanswered };
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.ClickAsync("Depodan iste");
        await place.Screen.ClickAsync("Formu değiştir");

        Assert.Null(place.Screen.Parts<QuantityField>().Single().Quantity);
        Assert.Contains("Depodan isteme için yanıt gelmedi; sipariş açılmış olabilir. Siparişler ve Ayırmalar sayfasına bakın.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(2, place.Screen.Buttons("Siparişler ve Ayırmalar").Count(b => b.Href == "/siparisler"));
        place.Answer = null;
        await place.Screen.TypeAsync("Miktar", "2");
        await place.Screen.ClickAsync("Depodan iste");
        Assert.NotEqual(place.Sent[0].IdempotencyKey, place.Sent[1].IdempotencyKey);
    }

    /// <summary>A refusal stands under the box it is about, also after another row was taken away, and the next press is a new request.</summary>
    [Fact]
    public async Task A_refusal_stands_at_its_line()
    {
        await using var place = new Place();
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.ClickAsync("Satır ekle");
        await place.ChooseAsync(1, Belt);
        await place.Screen.TypeAsync("Miktar", "4", nth: 1);
        place.Answer = new ApiResult
        {
            Errors = ["Gönderen lokasyonda satılabilir 1 var."], Available = 1,
            Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[1].quantity"] = ["Gönderen lokasyonda satılabilir 1 var."] },
        };
        await place.Screen.ClickAsync("Depodan iste");
        await place.Screen.ClickAsync("Satırı sil");

        Assert.Equal("Gönderen lokasyonda satılabilir 1 var.", place.Screen.Parts<QuantityField>().Single().Error);
        place.Answer = null;
        await place.Screen.ClickAsync("Depodan iste");
        Assert.Equal(Belt, Assert.Single(place.Sent[1].Lines).ProductId);
        Assert.NotEqual(place.Sent[0].IdempotencyKey, place.Sent[1].IdempotencyKey);
    }

    /// <summary>F-11: a box nobody can read stops the request.</summary>
    [Fact]
    public async Task An_unreadable_quantity_is_not_sent()
    {
        await using var place = new Place();
        await place.ShowAsync<CounterFetchPage>(Filled);
        await place.Screen.TypeAsync("Miktar", "abc");
        await place.Screen.ClickAsync("Depodan iste");

        Assert.Empty(place.Sent);
    }

    /// <summary>The price is optional, and only for who may see prices.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_price_is_for_who_may_see_prices(bool may)
    {
        await using var place = new Place(may ? [.. Seller, InventoryPermissions.PriceView] : Seller);
        await place.ShowAsync<CounterFetchPage>(Filled);
        Assert.Equal(may ? 1 : 0, place.Screen.Parts<LinePriceFields>().Count);
        if (may)
        {
            await place.Screen.TypeAsync("Fiyat", "12,5");
            await place.Screen.ClickAsync("Depodan iste");
            Assert.Equal(12.5m, Assert.Single(place.Sent).Lines[0].UnitPrice);
        }
    }

    /// <summary>F-1, F-10: Stok Çıkış leads there with what was typed; who may not ask for it reads how it comes here only where that is true.</summary>
    [Fact]
    public async Task Stock_exit_leads_to_the_form()
    {
        await using var place = new Place();
        await place.ShowAsync<StockExitPage>("stok-cikis");
        await place.ChooseAsync(0, Bearing);
        await place.Screen.TypeAsync("Miktar", "3");
        await place.Screen.RunAsync(() => place.Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(Ayse));

        Assert.Equal("/" + Filled, place.Screen.Button("Depodan getir").Href);
        var html = await place.HtmlAsync();
        Assert.Contains("Depo (DEPO) lokasyonunda 9 Adet var", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Transferler sayfası", html, StringComparison.Ordinal);

        await place.Screen.RunAsync(() => place.Screen.Parts<QuantityField>().Single().UnitIdChanged.InvokeAsync(Box));
        Assert.Contains("&miktar=30&", place.Screen.Button("Depodan getir").Href, StringComparison.Ordinal);

        // Goods for the bin are not a customer's.
        await place.Screen.RunAsync(() => place.Screen.Parts<MudTabs>().Single().ActivePanelIndexChanged.InvokeAsync(2));
        Assert.Empty(place.Screen.Buttons("Depodan getir"));
    }

    /// <summary>The shop has some of it: the depot is asked for what is missing, once more is typed than there is.</summary>
    [Fact]
    public async Task Stock_exit_asks_for_the_missing_part()
    {
        await using var place = new Place();
        place.Free[(Shop, Bearing)] = 2;
        await place.ShowAsync<StockExitPage>("stok-cikis");
        await place.ChooseAsync(0, Bearing);
        Assert.Empty(place.Screen.Buttons("Depodan getir"));
        await place.Screen.TypeAsync("Miktar", "2");
        Assert.Empty(place.Screen.Buttons("Depodan getir"));

        await place.Screen.TypeAsync("Miktar", "5");

        Assert.Equal($"/depodan-getir?gonderen={Depot}&urun={Bearing}&miktar=3", place.Screen.Button("Depodan getir").Href);
        Assert.Contains("Depo (DEPO) lokasyonunda 9 Adet var; eksik 3 Adet oradan istenir", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudTabs>().Single().ActivePanelIndexChanged.InvokeAsync(1));
        Assert.Single(place.Screen.Buttons("Depodan getir"));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudTabs>().Single().ActivePanelIndexChanged.InvokeAsync(2));
        Assert.Empty(place.Screen.Buttons("Depodan getir"));
        Assert.DoesNotContain("lokasyonunda 9 Adet var", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The other rows of the form would go: the button asks first; an empty row is nothing to ask about.</summary>
    [Theory]
    [InlineData("Devam et", true)]
    [InlineData("Vazgeç", false)]
    public async Task Stock_exit_asks_before_other_rows_go(string answer, bool leaves)
    {
        await using var place = new Place();
        await place.ShowAsync<StockExitPage>("stok-cikis");
        await place.ChooseAsync(0, Bearing);
        await place.Screen.TypeAsync("Miktar", "3");
        await place.Screen.ClickAsync("Satır ekle");
        Assert.NotNull(place.Screen.Button("Depodan getir").Href);
        await place.ChooseAsync(1, Belt);
        Assert.Null(place.Screen.Button("Depodan getir").Href);

        var asking = place.Screen.ClickAsync("Depodan getir");
        await place.UntilAsync(() => Task.FromResult(place.Screen.Buttons(answer).Count == 1));
        Assert.Contains("Formdaki öbür satırlar silinir. Devam edilsin mi?", await place.WindowsAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync(answer);
        await asking;

        Assert.Equal(1, place.Asked);
        Assert.Equal(leaves ? $"https://localhost/depodan-getir?gonderen={Depot}&urun={Bearing}&miktar=3" : "https://localhost/stok-cikis", place.Screen.Service<NavigationManager>().Uri);
    }

    /// <summary>The only row goes along with its quantity and its customer: nothing is lost, so nothing is asked.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("3", false)]
    [InlineData(null, true)]
    [InlineData("3", true)]
    public async Task Stock_exit_takes_its_only_row_along_without_a_question(string? quantity, bool customer)
    {
        await using var place = new Place();
        await place.FillExitAsync(quantity, customer);
        await place.Screen.ClickAsync("Satır ekle");
        var address = place.Screen.Button("Depodan getir").Href!;

        await place.GoAsync(address);

        Assert.Equal((0, "https://localhost" + address), (place.Asked, place.Address));
    }

    /// <summary>The window of the same product leads there with the product alone.</summary>
    [Theory]
    [InlineData("3", false, "urun={0}")]
    [InlineData("3", true, "urun={0}&miktar=3")]
    [InlineData("3", true, "urun={0}&musteri={1}")]
    [InlineData("3", true, "urun={0}&miktar=3&musteri={2}")]
    [InlineData("3", false, "urun={2}&miktar=3")]
    [InlineData("3", false, "miktar=3&not=urun={0}")]
    [InlineData(null, true, "urun={0}")]
    [InlineData("iki", false, "urun={0}&miktar=3")]
    public async Task Stock_exit_asks_when_the_address_leaves_something_behind(string? quantity, bool customer, string query)
    {
        await using var place = new Place();
        await place.FillExitAsync(quantity, customer);

        await place.GoAsync($"/depodan-getir?gonderen={Depot}&" + string.Format(CultureInfo.InvariantCulture, query, Bearing, Ayse.Id, Belt));

        Assert.Equal((1, "https://localhost/stok-cikis"), (place.Asked, place.Address));
        Assert.Contains(StockFormShop.Question, await place.WindowsAsync(), StringComparison.Ordinal);
    }

    /// <summary>The address has the missing part, not what was typed.</summary>
    [Fact]
    public async Task Stock_exit_asks_when_only_the_missing_part_goes_along()
    {
        await using var place = new Place();
        place.Free[(Shop, Bearing)] = 4;
        await place.FillExitAsync("10", customer: false);
        var address = place.Screen.Button("Depodan getir").Href!;
        Assert.EndsWith("&miktar=6", address, StringComparison.Ordinal);

        await place.GoAsync(address);

        Assert.Equal((1, "https://localhost/stok-cikis"), (place.Asked, place.Address));
    }

    /// <summary>An address has three decimals at most.</summary>
    [Fact]
    public async Task Stock_exit_asks_when_the_address_rounds_the_quantity()
    {
        await using var place = new Place();
        await place.FillExitAsync("1,2345", customer: false);
        Assert.Equal(1.2345m, place.Screen.Parts<QuantityField>().Single().Quantity);

        await place.GoAsync(place.Screen.Button("Depodan getir").Href!);

        Assert.Equal((1, "https://localhost/stok-cikis"), (place.Asked, place.Address));
    }

    /// <summary>The address counts in the base unit: three boxes of ten go along as 30.</summary>
    [Fact]
    public async Task Stock_exit_takes_boxes_along_without_a_question()
    {
        await using var place = new Place();
        await place.FillExitAsync("3", customer: false);
        await place.Screen.RunAsync(() => place.Screen.Parts<QuantityField>().Single().UnitIdChanged.InvokeAsync(Box));
        var address = place.Screen.Button("Depodan getir").Href!;
        Assert.EndsWith("&miktar=30", address, StringComparison.Ordinal);

        await place.GoAsync(address);

        Assert.Equal((0, "https://localhost" + address), (place.Asked, place.Address));
    }

    [Fact]
    public async Task Stock_exit_asks_before_a_typed_price_is_lost()
    {
        await using var place = new Place([.. Seller, InventoryPermissions.PriceView]);
        await place.FillExitAsync("3", customer: true);
        await place.Screen.TypeAsync("Fiyat (1 Adet)", "12,5");
        Assert.Equal(12.5m, place.Screen.Parts<LinePriceFields>().Single().Line.UnitPrice);

        await place.GoAsync(place.Screen.Button("Depodan getir").Href!);

        Assert.Equal((1, "https://localhost/stok-cikis"), (place.Asked, place.Address));
    }

    /// <summary>The address takes the row along, but not what became of it: the goods may be sold already.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Stock_exit_sent_without_an_answer_asks_before_it_goes_there(bool otherRow, bool changed)
    {
        await using var place = new Place { SaleAnswer = Unanswered };
        await place.FillExitAsync("3", customer: true);
        if (otherRow)
        {
            await place.Screen.ClickAsync("Satır ekle");
            await place.ChooseAsync(1, Belt);
        }

        await place.Screen.RunAsync(() => place.Screen.Parts<MudButton>().Single(b => b.Class?.Contains("op-save", StringComparison.Ordinal) == true).OnClick.InvokeAsync(new()));
        if (changed)
        {
            await place.Screen.TypeAsync("Not", "sabah");
        }

        if (otherRow)
        {
            _ = place.Screen.ClickAsync("Depodan getir");
            await place.UntilAsync(() => Task.FromResult(place.Screen.Buttons("Devam et").Count == 1));
            await place.Screen.ClickAsync("Devam et");
        }
        else
        {
            await place.GoAsync(place.Screen.Button("Depodan getir").Href!);
        }

        await place.UntilAsync(async () => (await place.WindowsAsync()).Contains(StockFormShop.UnknownQuestion, StringComparison.Ordinal));
        Assert.Equal("https://localhost/stok-cikis", place.Address);
    }

    /// <summary>"Devam et" is for the move it was said of: held back by something else, the form asks the next time.</summary>
    [Fact]
    public async Task Stock_exit_asks_again_after_a_move_that_did_not_happen()
    {
        await using var place = new Place();
        await place.FillExitAsync("3", customer: false);
        await place.Screen.ClickAsync("Satır ekle");
        await place.ChooseAsync(1, Belt);
        using (place.Screen.Service<NavigationManager>().RegisterLocationChangingHandler(context =>
        {
            context.PreventNavigation();
            return ValueTask.CompletedTask;
        }))
        {
            var asking = place.Screen.ClickAsync("Depodan getir");
            await place.UntilAsync(() => Task.FromResult(place.Screen.Buttons("Devam et").Count == 1));
            await place.Screen.ClickAsync("Devam et");
            await asking;
            Assert.Equal((1, "https://localhost/stok-cikis"), (place.Asked, place.Address));
        }

        await place.GoAsync("/bildirimler");

        Assert.Equal((2, "https://localhost/stok-cikis"), (place.Asked, place.Address));
        Assert.Contains(StockFormShop.Question, await place.WindowsAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task Without_the_right_the_way_is_named_only_when_it_is_open(bool mayTransfer, bool worksThere, bool named)
    {
        await using var place = new Place(may: mayTransfer ? [InventoryPermissions.StockExitSell, TransferPermissions.Create] : [InventoryPermissions.StockExitSell])
        {
            Seen = [new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Depot, "DEPO", "Depo", worksThere, 1, 1)],
        };
        await place.ShowAsync<StockExitPage>("stok-cikis");
        await place.Screen.RunAsync(() => place.Location.ValueChanged.InvokeAsync(Shop));
        await place.ChooseAsync(0, Bearing);

        Assert.Empty(place.Screen.Buttons("Depodan getir"));
        var html = await place.HtmlAsync();
        Assert.Contains("Depo (DEPO) lokasyonunda 9 Adet var", html, StringComparison.Ordinal);
        Assert.Equal(named, html.Contains("(buraya getirmek için: Transferler sayfası)", StringComparison.Ordinal));
    }

    /// <summary>The window of a product leads there from each other location that has some; never from the one the user works at.</summary>
    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    public async Task The_window_of_a_product_leads_to_the_form(bool mayAsk, bool worksAtShop, int buttons)
    {
        await using var place = new Place(mayAsk ? Seller : [InventoryPermissions.StockExitSell])
        {
            Seen = [new(Shop, "MGZ", "Mağaza", worksAtShop, 1, 1), new(Depot, "DEPO", "Depo", false, 1, 1), new(Branch, "SUBE", "Şube", false, 1, 1)],
        };
        place.Free[(Shop, Bearing)] = 2;
        place.Free[(Branch, Bearing)] = 0;
        await place.OpenProductAsync(Bearing);

        Assert.Equal(buttons, place.Screen.Buttons("Depodan getir").Count);
        if (buttons == 1)
        {
            Assert.Equal($"/depodan-getir?gonderen={Depot}&urun={Bearing}", place.Screen.Button("Depodan getir").Href);
        }
    }

    /// <summary>Without the locations the window cannot offer "Depodan getir": it says why, to a user who has the right.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_window_of_a_product_says_that_the_locations_could_not_be_read(bool mayAsk, bool fails)
    {
        await using var place = new Place(mayAsk ? Seller : [InventoryPermissions.StockExitSell]) { LocationsFail = fails };
        await place.OpenProductAsync(Bearing);

        Assert.Equal(mayAsk && fails, (await place.HtmlAsync()).Contains("Lokasyonlar okunamadı: Bağlantı yok.", StringComparison.Ordinal));
        Assert.Equal(mayAsk && !fails ? 1 : 0, place.Screen.Buttons("Depodan getir").Count);
    }

    private sealed class Place : IAsyncDisposable
    {
        public static readonly BinBranchSummary[] Two = [new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Depot, "DEPO", "Depo", false, 1, 1)];

        private readonly TransferScreenTests.Navigation navigation = new();
        private HtmlRootComponent root;
        private HtmlRootComponent windows;

        public Place(params string[] may) => Screen = ComponentRenderer.CreateFor(may.Length > 0 ? may : Seller, services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<ILiveTransport>(Live);
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton(Fake.Of<IOrdersClient>(async (name, args) =>
            {
                Assert.Equal(nameof(IOrdersClient.CreateAsync), name);
                Sent.Add((CreateOrderRequest)args[0]!);
                await SendGate;
                return Answer is { } refusal ? ApiResult<OrderOperationResult>.Failed(refusal) : Of(Written());
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>(async (name, _) =>
            {
                await (name == nameof(IInventoryClient.GetBinsAsync) ? Shelves : Task.CompletedTask);
                return name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => LocationsFail ? ApiResult<IReadOnlyList<BinBranchSummary>>.Failed(["Bağlantı yok."]) : Of(Seen),
                    nameof(IInventoryClient.GetStorageConditionsAsync) => Of<IReadOnlyList<StorageConditionInfo>>([]),
                    nameof(IInventoryClient.GetBinsAsync) => Of<IReadOnlyList<BinInfo>>([]),
                    _ => throw new NotSupportedException(name),
                };
            }));
            services.AddSingleton(Fake.Of<IStockClient>(async (_, args) =>
            {
                StockReads++;
                await StockGate;
                return Of(StockOf((Guid)args[0]!));
            }));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(IStockOperationsClient.GetFormAsync) => CardFails ? ApiResult<ProductStockForm>.Failed(["Kart okunamadı."]) : Of(Form((Guid)args[0]!)),
                nameof(IStockOperationsClient.GetReasonsAsync) => Of<IReadOnlyList<StockReasonInfo>>([]),
                nameof(IStockOperationsClient.SuggestAsync) => Of<IReadOnlyList<PickSuggestionInfo>>([]),
                nameof(IStockOperationsClient.GetLastSalePriceAsync) => Of(new LastSalePriceResult(null)),
                nameof(IStockOperationsClient.PostAsync) when SaleAnswer is { } answer => ApiResult<StockOperationResult>.Failed(answer),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(IPartiesClient.GetRetailAsync) => RetailIsThere ? Of(Retail) : ApiResult<PartyListItem>.Failed(["Bulunamadı."]),
                nameof(IPartiesClient.GetAsync) => Of(new PartySummary(Ayse.Id, Ayse.Code, Ayse.Title, Ayse.Kind, null, null, null, null, null, AyseIs.Customer, false, AyseIs.Active, default, null)),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.GetCurrentDeviceAsync)
                ? ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]) : ApiResult<ProductSummary>.Failed(["Kart okunamadı."]))));
        });

        /// <summary>How many questions came up since the page was shown.</summary>
        public int Asked { get; private set; }

        public string Address => navigation.Uri;

        /// <summary>What a sale is answered with.</summary>
        public ApiResult? SaleAnswer { get; init; }

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        public Guid Order { get; } = Guid.NewGuid();

        /// <summary>The locations the user sees.</summary>
        public IReadOnlyList<BinBranchSummary> Seen { get; init; } = Two;

        public Dictionary<(Guid Branch, Guid Product), decimal> Free { get; } = new() { [(Depot, Bearing)] = 9, [(Depot, Belt)] = 9 };

        public bool LocationsFail { get; init; }

        public bool CardFails { get; init; }

        public bool RetailIsThere { get; init; } = true;

        public (bool Customer, bool Active) AyseIs { get; init; } = (true, true);

        public int StockReads { get; private set; }

        /// <summary>Stock is answered once this is done.</summary>
        public Task StockGate { get; set; } = Task.CompletedTask;

        /// <summary>The shelves of a location.</summary>
        public Task Shelves { get; set; } = Task.CompletedTask;

        /// <summary>A request is answered once this is done.</summary>
        public Task SendGate { get; set; } = Task.CompletedTask;

        /// <summary>What a request is answered with instead of being written.</summary>
        public ApiResult? Answer { get; set; }

        public List<CreateOrderRequest> Sent { get; } = [];

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        public MudSelect<Guid?> Sender => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Nereden");

        public MudSelect<Guid?> Location => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon");

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        private ProductStockDetail StockOf(Guid product) => new(
            product, new ProductStockLevels(product, [.. Free.Where(f => f.Key.Product == product).Select(f => new BranchStockLevels(f.Key.Branch, f.Value, 0, 0, 0, 0, 0, []))]), []);

        private OrderOperationResult Written()
        {
            var transfer = Guid.NewGuid();
            var header = new OrderListItem(
                Order, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Shop, "MGZ", Ayse.Id, Ayse.Code, Ayse.Title, default, null, false, true, 1, null);
            return new OrderOperationResult(
                new OrderDetail(header, []) { Fetches = [new OrderFetch(transfer, "TR-000007", Depot, "DEPO", TransferStatus.Preparing, default, [])] }, null) { TransferId = transfer };
        }

        public async Task ShowAsync<T>(string address) where T : IComponent
        {
            navigation.NavigateTo(address);
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            root = await Screen.ShowAsync<T>([]);
            Screen.Service<IDialogService>().DialogInstanceAddedAsync += _ =>
            {
                Asked++;
                return Task.CompletedTask;
            };
        }

        /// <summary>Stok Çıkış with one row.</summary>
        public async Task FillExitAsync(string? quantity, bool customer)
        {
            await ShowAsync<StockExitPage>("stok-cikis");
            await ChooseAsync(0, Bearing);
            if (quantity is not null)
            {
                await Screen.TypeAsync("Miktar", quantity);
            }

            if (customer)
            {
                await Screen.RunAsync(() => Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(Ayse));
            }
        }

        /// <summary>A link is followed; a page with something unsaved may ask.</summary>
        public Task GoAsync(string address) => Screen.RunAsync(() =>
        {
            navigation.NavigateTo(address);
            return Task.CompletedTask;
        });

        public async Task OpenProductAsync(Guid product)
        {
            root = await Screen.ShowAsync<MudDialogProvider>([]);
            await Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<ProductDetailDialog>(null, new DialogParameters<ProductDetailDialog>
            {
                { d => d.Card, CardOf(product) }, { d => d.StockVisible, true },
            }));
            await UntilAsync(async () => (await HtmlAsync()).Contains("Satılabilir", StringComparison.Ordinal));
        }

        private static SearchCard CardOf(Guid product) => new(
            product, "RLM-1", "6205", "6205", Guid.NewGuid(), "SKF", Guid.NewGuid(), "Rulman", null, "Adet", true, ParseStatus.Parsed, [], null, SearchMatch.Key, false, false, null, null, null);

        public Task ChooseAsync(int line, Guid product) => Screen.RunAsync(() => Screen.Parts<ProductPicker>()[line].ValueChanged.InvokeAsync(Form(product)));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task<string> WindowsAsync() => Screen.HtmlAsync(windows);

        public async Task UntilAsync(Func<Task<bool>> done)
        {
            for (var i = 0; i < 100; i++)
            {
                if (await done())
                {
                    return;
                }

                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            Assert.Fail(await HtmlAsync());
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
