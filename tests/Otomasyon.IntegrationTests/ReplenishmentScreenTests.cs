#pragma warning disable BL0006 // The render tree is the only way to see what a closed select offers.
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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
    private const string SearchBox = "İç kod ya da tam kod içinde";

    // Longer than a list waits for the next letter: a search that is to come has come by then.
    private static readonly TimeSpan SearchCame = TimeSpan.FromMilliseconds(600);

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

    /// <summary>P-7: the second fifty come under the first, and a list that changed below them is not moved under the user.</summary>
    [Fact]
    public async Task The_report_goes_on_and_says_that_it_changed()
    {
        static MinMaxRow At(int i) => Few with { ProductId = Guid.NewGuid(), InternalCode = $"RLM-{i:000000}" };
        await using var shop = new Shop { Levels = query => new(80, [.. Enumerable.Range(query.Skip + 1, Math.Min(50, 80 - query.Skip)).Select(At)], 80, 0) };
        await shop.ShowAsync<MinMaxPage>();
        await shop.Screen.ClickAsync("Daha fazla göster (50 / 80)");
        Assert.Equal([0, 50], shop.LevelQueries.Select(q => q.Skip));
        var html = await shop.HtmlAsync();
        Assert.All(["RLM-000001", "RLM-000051", "RLM-000080"], code => Assert.Contains(code, html, StringComparison.Ordinal));

        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Store]));
        await shop.UntilAsync(() => shop.Screen.Buttons("Yenile").Count == 1);
        Assert.Contains("Liste değişti", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(2, shop.LevelQueries.Count);
        await shop.Screen.ClickAsync("Yenile");
        Assert.Equal((3, 0), (shop.LevelQueries.Count, shop.LevelQueries[^1].Skip));
        Assert.Empty(shop.Screen.Buttons("Yenile"));
    }

    /// <summary>P-7: an answer to filters the user has left is not shown.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_late_page_of_the_report_does_not_join_another_list(bool more)
    {
        var late = new TaskCompletionSource();
        await using var shop = new Shop { Levels = _ => new(2, [Few with { InternalCode = "RLM-000001" }], 2, 1) };
        await shop.ShowAsync<MinMaxPage>();
        shop.Levels = _ => new(2, [Few with { InternalCode = "RLM-000002" }], 2, 1);
        shop.HoldLevels = _ => late.Task;
        var older = more ? shop.Screen.ClickAsync("Daha fazla göster (1 / 2)") : shop.Screen.TypeAsync("İç kod ya da tam kod içinde", "62 05");
        await shop.UntilAsync(() => shop.LevelQueries.Count == 2);

        shop.HoldLevels = null;
        shop.Levels = _ => new(1, [Few with { InternalCode = "RLM-000003" }], 2, 1);
        await shop.ChooseAsync("Lokasyon", Store);
        late.SetResult();
        await older;
        var html = await shop.HtmlAsync();
        Assert.Contains("RLM-000003", html, StringComparison.Ordinal);
        Assert.DoesNotContain("RLM-000002", html, StringComparison.Ordinal);
    }

    /// <summary>P-7: another page may ask for a location; one the user does not see is not asked of the server.</summary>
    [Fact]
    public async Task The_report_opens_at_the_location_of_its_address()
    {
        await using var asked = new Shop { Device = "DEPO" };
        asked.At($"/min-maks-raporu?lokasyon={asked.IdOf("ŞUBE")}");
        await asked.ShowAsync<MinMaxPage>();
        Assert.Equal(asked.IdOf("ŞUBE"), Assert.Single(asked.LevelQueries).BranchId);

        await using var unseen = new Shop { Device = "DEPO" };
        unseen.At($"/min-maks-raporu?lokasyon={Guid.NewGuid()}");
        await unseen.ShowAsync<MinMaxPage>();
        Assert.Equal(Depot, Assert.Single(unseen.LevelQueries).BranchId);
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
            ? ["Satılabilir 4 · Yolda 6 · İstenen 5", "Min 10 / Maks 30 · Gönderende boşta 21"]
            : ["<td>4</td>", "<td>6</td>", "<td>5</td>", "<td>10 / 30</td>", "<td>21</td>", "Gönderende boşta"];
        Assert.All(figures, text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.All(["İkmal Önerisi", "6205 ZZ", "RLM-000001", "SKF", ">Adet<", "0 seçili", "3 ürün min altında ama gönderende boşta mal yok", $"/min-maks-raporu?lokasyon={Store}"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal([15m], shop.Quantities);
        Assert.True(shop.Screen.Button("Transfer aç").Disabled);
        Assert.DoesNotContain("Gönderende boşta: 21", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Depoda", html, StringComparison.Ordinal); // a store may send too

        // More than the sender has is asked for on purpose: said, not stopped.
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "22");
        Assert.Contains("Gönderende boşta: 21", await shop.HtmlAsync(), StringComparison.Ordinal);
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
        var html = await shop.BarAsync();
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
        Assert.Contains("Sunucuya ulaşılamadı.", await shop.BarAsync(), StringComparison.Ordinal);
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
        Assert.Contains("işlem kaydedilmiş olabilir", await shop.BarAsync(), StringComparison.Ordinal);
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
        Assert.Contains("Transfer için yanıt gelmedi; açılmış olabilir.", await shop.BarAsync(), StringComparison.Ordinal);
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

    /// <summary>
    /// P-2, P-5: what a press came to is said where the button is, however long the list; a refusal of a row is said there too, by
    /// the product's code, and stays when the row leaves the list.
    /// </summary>
    [Fact]
    public async Task A_refusal_is_said_beside_the_button_and_outlives_its_row()
    {
        await using var shop = new Shop
        {
            Answer = new ApiResult
            {
                Errors = ["x"],
                Fields = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["targetBranchId"] = ["Bu lokasyona transfer açılamaz."], ["lines[1].productId"] = ["Ürün pasif."], ["lines[0].serial"] = ["Seri no gerekli."],
                },
            },
        };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.SelectAsync(Grease);
        await shop.Screen.ClickAsync("Transfer aç");

        string[] said = ["Bu lokasyona transfer açılamaz.", "GRS-000001: Ürün pasif.", "RLM-000001: Seri no gerekli."];
        var bar = await shop.BarAsync();
        Assert.All(said, text => Assert.Contains(text, bar, StringComparison.Ordinal));
        Assert.Equal([$"#ikmal-{Bearing.ProductId}"], shop.Scripts.Shown);

        shop.Offered = new([Bearing], 1, 0);
        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
        await shop.UntilAsync(() => shop.Quantities.Count == 1);
        bar = await shop.BarAsync();
        Assert.All(said, text => Assert.Contains(text, bar, StringComparison.Ordinal));
        Assert.Contains("1 seçili ürün artık önerilmiyor", bar, StringComparison.Ordinal);

        // It can be put away, so that it does not cover the list for good.
        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudIconButton>().Single(b => Equals(b.UserAttributes.GetValueOrDefault("aria-label"), "Mesajı kapat")).OnClick.InvokeAsync(null));
        bar = await shop.BarAsync();
        Assert.All([.. said, "artık önerilmiyor"], text => Assert.DoesNotContain(text, bar, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refusal_of_the_whole_request_is_said_beside_the_button()
    {
        await using var shop = new Shop { Answer = new ApiResult { Errors = ["Bu lokasyonda işlem yetkiniz yok."] } };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.ClickAsync("Transfer aç");

        Assert.Contains("Bu lokasyonda işlem yetkiniz yok.", await shop.BarAsync(), StringComparison.Ordinal);
        Assert.Empty(shop.Scripts.Shown);
    }

    /// <summary>P-3: a quantity the user typed is the user's, also when it is what is suggested now or comes to be suggested later.</summary>
    [Fact]
    public async Task A_typed_quantity_stays_though_a_suggestion_was_the_same()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.Screen.TypeAsync("Miktar", "12"); // suggested 15
        await shop.Screen.TypeAsync("Miktar", "3", nth: 1);
        await shop.Screen.TypeAsync("Miktar", "4", nth: 1); // what was suggested
        foreach (var (bearing, grease) in new[] { (12m, 5m), (20m, 6m) })
        {
            shop.Offered = new([Bearing with { Suggested = bearing }, Grease with { Suggested = grease }, Belt with { Suggested = bearing }], 3, 0);
            shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
            await shop.UntilAsync(() => shop.Quantities.Count == 3 && shop.Quantities[2] == bearing); // nobody touched the belt
            Assert.Equal([12m, 4m, bearing], shop.Quantities);
        }
    }

    /// <summary>P-4: the count is of the products that are off the list now.</summary>
    [Fact]
    public async Task A_product_that_is_suggested_again_is_not_said_to_be_gone()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.SelectAsync(Grease);
        async Task OfferAsync(params ReplenishmentItem[] items)
        {
            shop.Offered = new(items, items.Length, 0);
            shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
            await shop.UntilAsync(() => shop.Quantities.Count == items.Length);
        }

        await OfferAsync(Belt);
        Assert.Contains("2 seçili ürün artık önerilmiyor", await shop.BarAsync(), StringComparison.Ordinal);
        await OfferAsync(Bearing, Belt);
        Assert.Contains("1 seçili ürün artık önerilmiyor", await shop.BarAsync(), StringComparison.Ordinal);
        await OfferAsync(Bearing, Grease, Belt);
        Assert.DoesNotContain("artık önerilmiyor", await shop.BarAsync(), StringComparison.Ordinal);
    }

    /// <summary>C-2: the lists search while the user types, and a search counts before a press of a button that follows it.</summary>
    [Fact]
    public async Task The_lists_search_while_the_user_types()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.KeyAsync(SearchBox, "62 05");
        await shop.UntilAsync(() => shop.Asked[^1].Text == "62 05");
        Assert.Equal(0, shop.SelectedCount);

        await shop.SelectAsync(Bearing);
        await shop.Screen.KeyAsync(SearchBox, "62 06");
        await shop.Screen.LeaveBoxAsync(SearchBox);
        Assert.Equal(("62 06", 0), (shop.Asked[^1].Text, shop.SelectedCount));

        await using var report = new Shop();
        await report.ShowAsync<MinMaxPage>();
        await report.Screen.KeyAsync(SearchBox, "62 05");
        await report.UntilAsync(() => report.LevelQueries[^1].Text == "62 05");
    }

    /// <summary>P-8: a search that was still to come when the button was pressed leaves a request whose answer is lost as it is.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_search_still_to_come_does_not_empty_a_lost_request(bool resent)
    {
        var gate = new TaskCompletionSource();
        await using var shop = new Shop { Gate = gate.Task, Answer = await LostAsync(null) };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "3");
        await shop.Screen.KeyAsync(SearchBox, "62 05");
        var sending = shop.Screen.ClickAsync("Transfer aç");
        await shop.UntilAsync(() => shop.Sent.Count == 1);
        await Task.Delay(SearchCame, TestContext.Current.CancellationToken);
        gate.SetResult();
        await sending;

        Assert.Equal((2, 1), (shop.Asked.Count, shop.SelectedCount));
        Assert.Equal([3m, 4m], shop.Quantities);
        Assert.False(shop.Screen.Button("Yeniden gönder").Disabled);

        // It counts once the page is done with the request, and what the page said of the request is still there.
        shop.Answer = new ApiResult { Errors = ["Bu lokasyonda işlem yetkiniz yok."] };
        await shop.Screen.ClickAsync(resent ? "Yeniden gönder" : "Formu değiştir");
        Assert.Equal((3, "62 05"), (shop.Asked.Count, shop.Asked[^1].Text));
        Assert.Contains(resent ? "Bu lokasyonda işlem yetkiniz yok." : "Transfer için yanıt gelmedi; açılmış olabilir.", await shop.BarAsync(), StringComparison.Ordinal);
        Assert.Equal(resent ? 2 : 1, shop.Sent.Count);
        Assert.Same(shop.Sent[0], shop.Sent[^1]);
    }

    /// <summary>P-8: nor does it take the goods away while the list is read again before the request; that reading is of the list the user sees.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_search_still_to_come_does_not_empty_the_request_before_it_goes(bool changed)
    {
        var reading = new TaskCompletionSource();
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        shop.HoldRead = _ => reading.Task;
        if (changed)
        {
            shop.Offered = new([Bearing with { Suggested = 2 }, Grease], 2, 0);
        }

        await shop.Screen.KeyAsync(SearchBox, "62 05");
        var sending = shop.Screen.ClickAsync("Transfer aç");
        await shop.UntilAsync(() => shop.Asked.Count == 2);
        await Task.Delay(SearchCame, TestContext.Current.CancellationToken);
        Assert.Equal(2, shop.Asked.Count);
        Assert.Null(shop.Asked[1].Text);
        shop.HoldRead = null;
        reading.SetResult();
        await sending;

        if (changed)
        {
            Assert.Empty(shop.Sent);
            Assert.Equal((3, "62 05"), (shop.Asked.Count, shop.Asked[^1].Text));
            Assert.Contains("Öneri değişti; gözden geçirip yeniden açın.", await shop.BarAsync(), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(Bearing.ProductId, Assert.Single(Assert.Single(shop.Sent).Lines!).ProductId);
        }
    }

    /// <summary>
    /// P-8: after a refusal the search that waited brings its list, with nothing chosen as for every search; the refusal stands in
    /// the bar by the products' codes until the next search or press.
    /// </summary>
    [Fact]
    public async Task A_search_that_waited_for_a_refusal_leaves_it_readable()
    {
        var gate = new TaskCompletionSource();
        await using var shop = new Shop
        {
            Gate = gate.Task,
            Answer = new ApiResult { Errors = ["Ürün pasif."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].productId"] = ["Ürün pasif."] } },
        };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "3");
        await shop.Screen.KeyAsync(SearchBox, "62 05");
        var sending = shop.Screen.ClickAsync("Transfer aç");
        await shop.UntilAsync(() => shop.Sent.Count == 1);
        await Task.Delay(SearchCame, TestContext.Current.CancellationToken);
        Assert.Equal((2, 1, 3m), (shop.Asked.Count, shop.SelectedCount, shop.Quantities[0]));

        shop.Offered = new([Grease, Bearing], 2, 0);
        gate.SetResult();
        await sending;
        Assert.Equal((3, "62 05"), (shop.Asked.Count, shop.Asked[^1].Text));
        Assert.Equal(0, shop.SelectedCount);
        Assert.Equal([4m, 15m], shop.Quantities);
        Assert.Contains("RLM-000001: Ürün pasif.", await shop.BarAsync(), StringComparison.Ordinal);

        await shop.Screen.TypeAsync(SearchBox, "62 06");
        Assert.DoesNotContain("Ürün pasif.", await shop.BarAsync(), StringComparison.Ordinal);
    }

    /// <summary>P-8: a location that changes under a request waits like a search, and the request keeps the locations of the list.</summary>
    [Fact]
    public async Task A_location_changed_under_a_request_waits_for_its_end()
    {
        var reading = new TaskCompletionSource();
        await using var shop = new Shop { Answer = new ApiResult { Errors = ["Bu lokasyonda işlem yetkiniz yok."] } };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        shop.HoldRead = _ => reading.Task;
        var sending = shop.Screen.ClickAsync("Transfer aç");
        await shop.UntilAsync(() => shop.Asked.Count == 2);
        await shop.ChooseAsync("Gönderen", Store).WaitAsync(SearchCame, TestContext.Current.CancellationToken); // nothing is read now
        await shop.ChooseAsync("Teslim alan", shop.IdOf("ŞUBE"));
        Assert.Equal(2, shop.Asked.Count);
        shop.HoldRead = null;
        reading.SetResult();
        await sending;

        var sent = Assert.Single(shop.Sent);
        Assert.Equal((Depot, Store, 1), (sent.SourceBranchId, sent.TargetBranchId, sent.Lines!.Count));
        Assert.Equal((Store, shop.IdOf("ŞUBE"), null), shop.Asked[^1]);
        Assert.Equal(3, shop.Asked.Count);
        Assert.Contains("Bu lokasyonda işlem yetkiniz yok.", await shop.BarAsync(), StringComparison.Ordinal);
    }

    /// <summary>P-8: a request that nothing is chosen for is not sent.</summary>
    [Fact]
    public async Task Nothing_is_sent_when_nothing_is_chosen_any_more()
    {
        var reading = new TaskCompletionSource();
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        shop.HoldRead = _ => reading.Task;
        var sending = shop.Screen.ClickAsync("Transfer aç");
        await shop.UntilAsync(() => shop.Asked.Count == 2);
        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudCheckBox<bool>>().First().ValueChanged.InvokeAsync(false));
        reading.SetResult();
        await sending;

        Assert.Empty(shop.Sent);
        await shop.SelectAsync(Bearing); // and the page goes on
        await shop.Screen.ClickAsync("Transfer aç");
        Assert.Single(shop.Sent);
    }

    /// <summary>P-9: one character asks nothing and the list stays with its choice; what reads the list again reads the search it shows.</summary>
    [Fact]
    public async Task One_character_leaves_the_suggestions_as_they_are()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.Screen.KeyAsync(SearchBox, "6");
        await Task.Delay(SearchCame, TestContext.Current.CancellationToken);
        Assert.Single(shop.Asked);

        await shop.Screen.KeyAsync(SearchBox, "62");
        await shop.UntilAsync(() => shop.Asked.Count == 2 && shop.Quantities.Count == 2);
        await shop.SelectAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "3");
        foreach (var typed in new[] { "6", " 6 ", "62", "62 " })
        {
            await shop.Screen.KeyAsync(SearchBox, typed);
            await Task.Delay(SearchCame, TestContext.Current.CancellationToken);
            Assert.Equal((2, 1, 3m), (shop.Asked.Count, shop.SelectedCount, shop.Quantities[0]));
        }

        await shop.Screen.KeyAsync(SearchBox, "6");
        await Task.Delay(SearchCame, TestContext.Current.CancellationToken);
        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
        await shop.UntilAsync(() => shop.Asked.Count == 3);
        shop.Answer = new ApiResult { Errors = ["Bu lokasyonda işlem yetkiniz yok."] };
        await shop.Screen.ClickAsync("Transfer aç");
        await shop.ChooseAsync("Teslim alan", shop.IdOf("ŞUBE"));
        Assert.Equal(["62", "62", "62", "62"], shop.Asked.Skip(1).Select(a => a.Text));

        await shop.Screen.KeyAsync(SearchBox, "");
        await shop.UntilAsync(() => shop.Asked[^1].Text is null);
        Assert.Equal(6, shop.Asked.Count);
    }

    /// <summary>P-9: a search that could not be read is asked again though the list has not another one yet.</summary>
    [Fact]
    public async Task A_search_that_failed_is_asked_again()
    {
        await using var shop = new Shop { Unreadable = true };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.Screen.TypeAsync(SearchBox, "62");
        shop.Unreadable = false;
        await shop.Screen.TypeAsync(SearchBox, "6");
        Assert.Equal([null, "62"], shop.Asked.Select(a => a.Text));
        await shop.Screen.TypeAsync(SearchBox, "62");
        Assert.Equal([null, "62", "62"], shop.Asked.Select(a => a.Text));
        Assert.Equal(2, shop.Quantities.Count);
    }

    /// <summary>P-9: the report, its live read, its other filters and its Excel file keep the search the list shows.</summary>
    [Fact]
    public async Task One_character_leaves_the_report_as_it_is()
    {
        await using var shop = new Shop { Levels = _ => new(1, [Few], 1, 0) };
        await shop.ShowAsync<MinMaxPage>();
        await shop.Screen.KeyAsync(SearchBox, "62");
        await shop.UntilAsync(() => shop.LevelQueries.Count == 2);
        await shop.Screen.KeyAsync(SearchBox, "6");
        await Task.Delay(SearchCame, TestContext.Current.CancellationToken);

        Assert.Equal(2, shop.LevelQueries.Count);
        Assert.Contains("RLM-000001", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.EndsWith("&q=62", shop.Screen.Parts<ExcelExportButton>().Single().Query!(), StringComparison.Ordinal);
        shop.Live.Send(new LiveSignal(LiveTopic.Catalog, [], [], []));
        await shop.UntilAsync(() => shop.LevelQueries.Count == 3);
        await shop.ChooseAsync("Lokasyon", Store);
        Assert.Equal([null, "62", "62", "62"], shop.LevelQueries.Select(q => q.Text));

        await shop.Screen.KeyAsync(SearchBox, "");
        await shop.UntilAsync(() => shop.LevelQueries.Count == 5);
        Assert.Null(shop.LevelQueries[^1].Text);
        Assert.DoesNotContain("q=", shop.Screen.Parts<ExcelExportButton>().Single().Query!(), StringComparison.Ordinal);
    }

    /// <summary>P-10: what the last press came to stands first; the older notice of a lost request is below it.</summary>
    [Fact]
    public async Task The_result_of_the_last_press_comes_before_an_older_notice()
    {
        await using var shop = new Shop { Answer = await LostAsync(null) };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        await shop.Screen.ClickAsync("Transfer aç");
        await shop.Screen.ClickAsync("Formu değiştir");

        async Task PressAsync(string said)
        {
            await shop.SelectAsync(Bearing);
            await shop.Screen.ClickAsync("Transfer aç");
            var bar = await shop.BarAsync();
            Assert.InRange(bar.IndexOf(said, StringComparison.Ordinal), 0, bar.IndexOf("Transfer için yanıt gelmedi", StringComparison.Ordinal));
        }

        shop.Answer = new ApiResult { Errors = ["Bu lokasyonda işlem yetkiniz yok."] };
        await PressAsync("Bu lokasyonda işlem yetkiniz yok.");
        shop.Unreadable = true;
        await PressAsync("Sunucuya ulaşılamadı.");
        shop.Unreadable = false;
        shop.Offered = new([Bearing with { Suggested = 2 }, Grease], 2, 0);
        await PressAsync("Öneri değişti");
        shop.Offered = new([Grease], 1, 0);
        await shop.Screen.ClickAsync("Transfer aç");
        var gone = await shop.BarAsync();
        Assert.InRange(gone.IndexOf("artık önerilmiyor", StringComparison.Ordinal), 0, gone.IndexOf("Transfer için yanıt gelmedi", StringComparison.Ordinal));
    }

    /// <summary>
    /// P-11, P-12: the place a screen reader listens to is there from the start and empty while there is nothing to say, also
    /// while a request goes again; the button that puts the message away is not a part of it.
    /// </summary>
    [Fact]
    public async Task The_message_has_one_place_that_is_empty_until_there_is_one()
    {
        await using var shop = new Shop { Answer = await LostAsync(null) };
        await shop.ShowAsync<ReplenishmentPage>();
        Assert.Equal("", await shop.StatusAsync());
        await shop.SelectAsync(Bearing);
        await shop.Screen.ClickAsync("Transfer aç");
        Assert.Contains("işlem kaydedilmiş olabilir", await shop.StatusAsync(), StringComparison.Ordinal);

        var gate = new TaskCompletionSource();
        (shop.Gate, shop.Answer) = (gate.Task, new ApiResult { Errors = ["Bu lokasyonda işlem yetkiniz yok."] });
        var sending = shop.Screen.ClickAsync("Yeniden gönder");
        await shop.UntilAsync(() => shop.Sent.Count == 2);
        Assert.Equal("", await shop.StatusAsync());
        Assert.DoesNotContain("Mesajı kapat", await shop.BarAsync(), StringComparison.Ordinal);

        gate.SetResult();
        await sending;
        Assert.Contains("Bu lokasyonda işlem yetkiniz yok.", await shop.StatusAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("Mesajı kapat", await shop.StatusAsync(), StringComparison.Ordinal);
        Assert.Contains("Mesajı kapat", await shop.BarAsync(), StringComparison.Ordinal);
    }

    /// <summary>P-7: an answer to a question the user has left is not shown, whichever comes first.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_late_answer_does_not_replace_a_newer_list(bool live)
    {
        var late = new TaskCompletionSource();
        await using var shop = new Shop();
        await shop.ShowAsync<ReplenishmentPage>();
        shop.Offered = new([Belt], 1, 0);
        shop.HoldRead = _ => late.Task;
        var read = shop.Asked.Count;
        var older = Task.CompletedTask;
        if (live)
        {
            shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
        }
        else
        {
            older = shop.Screen.TypeAsync("İç kod ya da tam kod içinde", "SPA");
        }

        await shop.UntilAsync(() => shop.Asked.Count == read + 1);
        shop.HoldRead = null;
        shop.Offered = new([Bearing, Grease], 2, 0);
        await shop.ChooseAsync("Teslim alan", shop.IdOf("ŞUBE"));
        Assert.Equal([15m, 4m], shop.Quantities);

        late.SetResult();
        await older;
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal([15m, 4m], shop.Quantities);
    }

    /// <summary>P-7: a live read that a request overtook changes nothing under it, and is made again if the request is refused.</summary>
    [Fact]
    public async Task A_live_read_overtaken_by_a_request_waits_for_its_end()
    {
        var (late, gate) = (new TaskCompletionSource(), new TaskCompletionSource());
        await using var shop = new Shop { Gate = gate.Task, Answer = new ApiResult { Errors = ["Bu lokasyonda işlem yetkiniz yok."] } };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        shop.Offered = new([Bearing with { Suggested = 20 }, Grease], 2, 0);
        shop.HoldRead = _ => late.Task;
        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
        await shop.UntilAsync(() => shop.Asked.Count == 2);

        shop.HoldRead = null;
        var sending = shop.Screen.ClickAsync("Transfer aç");
        await shop.UntilAsync(() => shop.Sent.Count == 1);
        late.SetResult();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal([15m, 4m], shop.Quantities);
        Assert.Equal(3, shop.Asked.Count);

        gate.SetResult();
        await sending;
        await shop.UntilAsync(() => shop.Quantities.SequenceEqual([20m, 4m]));
        Assert.Equal(4, shop.Asked.Count);
    }

    [Fact]
    public async Task Two_quick_presses_open_one_transfer()
    {
        var gate = new TaskCompletionSource();
        await using var shop = new Shop { Gate = gate.Task };
        await shop.ShowAsync<ReplenishmentPage>();
        await shop.SelectAsync(Bearing);
        var button = shop.Screen.Button("Transfer aç");
        var pressed = shop.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(null), button.OnClick.InvokeAsync(null)));
        await shop.UntilAsync(() => shop.Sent.Count > 0);
        gate.SetResult();
        await pressed;

        Assert.Single(shop.Sent);
        Assert.Equal(2, shop.Asked.Count);
    }

    [Theory]
    [InlineData(false, "Transfer yapabileceğiniz bir lokasyon yok.")]
    [InlineData(true, "Mal gönderilebilecek başka bir lokasyon görmüyorsunuz.")]
    public async Task Somebody_with_nowhere_to_send_from_or_to_is_told_so(bool operates, string said)
    {
        await using var shop = new Shop { Places = [new(Depot, "DEPO", "Merkez Depo") { CanOperate = operates, IsWarehouse = true }] };
        await shop.ShowAsync<ReplenishmentPage>();

        var html = await shop.HtmlAsync();
        Assert.Contains(said, html, StringComparison.Ordinal);
        Assert.DoesNotContain("Min altında gönderilecek ürün yok", html, StringComparison.Ordinal);
        Assert.Empty(shop.Asked);
        Assert.True(shop.Screen.Button("Transfer aç").Disabled);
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
        Assert.Equal([$"#ikmal-{items[119].ProductId}"], shop.Scripts.Shown);
        Assert.Contains("RLM-000120: Ürün pasif.", await shop.BarAsync(), StringComparison.Ordinal);

        await shop.Screen.ClickAsync("Seçimi kaldır");
        Assert.Contains("0 seçili", await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>A cut connection, or a gateway that answered for the server.</summary>
    private static async Task<ApiResult> LostAsync(int? status) => status is { } code
        ? await ApiHttpTests.AnsweredAsync((HttpStatusCode)code, string.Empty)
        : new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    /// <summary>Remembers what the pages ask of the browser; it answers nothing.</summary>
    private sealed class ScriptCalls : IJSRuntime
    {
        public List<(string Name, object?[] Args)> Calls { get; } = [];

        /// <summary>What was brought into view.</summary>
        public IEnumerable<object?> Shown => Calls.Where(c => c.Name.EndsWith("scrollIntoView", StringComparison.Ordinal)).Select(c => c.Args[0]);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Calls.Add((identifier, args ?? []));
            return ValueTask.FromResult<TValue>(default!);
        }
    }

    /// <summary>The two pages with their clients.</summary>
    private sealed class Shop : IAsyncDisposable
    {
        public static readonly Guid Opened = Guid.NewGuid();

        /// <summary>The user works at the first warehouse and the first store, and only sees the others.</summary>
        public IReadOnlyList<StockBranchSummary> Places { get; init; } =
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
                services.AddSingleton<IJSRuntime>(Scripts);
                services.AddSingleton(Fake.Of<IReplenishmentClient>(async (name, args) =>
                {
                    if (name == nameof(IReplenishmentClient.GetSuggestionsAsync))
                    {
                        Asked.Add(((Guid)args[0]!, (Guid)args[1]!, (string?)args[2]));
                        var offered = Unreadable
                            ? ApiResult<ReplenishmentList>.Failed(["Sunucuya ulaşılamadı."])
                            : ApiResult<ReplenishmentList>.Success(Offered);
                        await (HoldRead?.Invoke(Asked[^1]) ?? Task.CompletedTask);
                        return offered;
                    }

                    LevelQueries.Add((MinMaxQuery)args[0]!);
                    var levels = ApiResult<MinMaxList>.Success(Levels(LevelQueries[^1]));
                    await (HoldLevels?.Invoke(LevelQueries[^1]) ?? Task.CompletedTask);
                    return levels;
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
        public Func<MinMaxQuery, MinMaxList> Levels { get; set; } = _ => new(0, [], 0, 0);

        /// <summary>What a read of the report waits for once the server has its answer.</summary>
        public Func<MinMaxQuery, Task>? HoldLevels { get; set; }

        /// <summary>The same for a read of the suggestions.</summary>
        public Func<(Guid Source, Guid Target, string? Text), Task>? HoldRead { get; set; }

        public ScriptCalls Scripts { get; } = new();

        /// <summary>The page is reached by this address.</summary>
        public void At(string address) => navigation.NavigateTo(address);

        public List<MinMaxQuery> LevelQueries { get; } = [];

        /// <summary>The suggestions as the server has them now.</summary>
        public ReplenishmentList Offered { get; set; } = new([Bearing, Grease], 2, 0);

        public bool Unreadable { get; set; }

        /// <summary>Every read of the suggestions: from, to and the text searched for.</summary>
        public List<(Guid Source, Guid Target, string? Text)> Asked { get; } = [];

        public List<OpenTransferRequest> Sent { get; } = [];

        /// <summary>What an opening is answered with instead of being done.</summary>
        public ApiResult? Answer { get; set; }

        public Task Gate { get; set; } = Task.CompletedTask;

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

        /// <summary>The bar that stays at the bottom of the screen, with all that stands in it.</summary>
        public async Task<string> BarAsync()
        {
            var html = await HtmlAsync();
            return html[html.IndexOf("class=\"count-bar", StringComparison.Ordinal)..];
        }

        /// <summary>What the bar tells a screen reader.</summary>
        public async Task<string> StatusAsync()
        {
            var inside = Regex.Match(await BarAsync(), """role="status"[^>]*>(?<text>(?:(?<open><div)|(?<-open></div>)|(?!</?div).)*)(?(open)(?!))</div>""", RegexOptions.Singleline);
            Assert.True(inside.Success, "Nothing in the bar speaks.");
            return inside.Groups["text"].Value.Trim();
        }

        public Task ChooseAsync(string label, Guid? branchId) => Screen.RunAsync(() =>
            Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == label).ValueChanged.InvokeAsync(branchId));

        public async Task UntilAsync(Func<bool> seen)
        {
            // Asked on the renderer's own thread: a live read may be drawing at this moment.
            var now = false;
            for (var i = 0; i < 100 && !now; i++)
            {
                await Task.Delay(i == 0 ? 0 : 50);
                await Screen.RunAsync(() =>
                {
                    now = seen();
                    return Task.CompletedTask;
                });
            }

            Assert.True(now, "The screen did not follow.");
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
