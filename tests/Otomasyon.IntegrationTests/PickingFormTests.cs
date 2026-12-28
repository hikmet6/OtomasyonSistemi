using System.Net;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Picking;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The pick panel and "Toplananları gir" as they are used (T2-04, P-4, P-5, P-13): which goods a send names, what stays after
/// a refusal, and that a send repeated after a lost answer is the same one. The page is drawn whole; its clients answer from here.
/// </summary>
public sealed class PickingFormTests
{
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Boxed = Guid.NewGuid();
    private static readonly Guid Open = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly BinInfo Listed = new(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo Other = Listed with { Id = Guid.NewGuid(), Code = "AC05" };

    private static BinContentRow Goods(int day, decimal quantity, Guid condition) =>
        new(Product, "RLM-1", "6205", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 11, day), condition, quantity, DocumentRef.None);

    [Fact]
    public async Task The_panel_names_the_batch_only_when_a_row_was_tapped()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false); // the line's own button fills the panel
        Assert.Equal(shop.Rows[0], shop.Screen.Parts<BinRowPicker>().Single().Value); // the oldest is shown

        await shop.PickAsync();
        Assert.Equal((Listed.Id, 4m, (Guid?)null, (Guid?)Boxed), shop.Taken(0)); // four lie there in two batches

        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.TapAsync(shop.Rows[1]);
        await shop.PickAsync();
        Assert.Equal((Listed.Id, 4m, (Guid?)shop.Rows[1].BatchId, (Guid?)Boxed), shop.Taken(1));
    }

    [Fact]
    public async Task Goods_with_a_lot_are_named_by_their_batch()
    {
        await using var shop = new Shop();
        shop.Rows = [shop.Rows[0], shop.Rows[1] with { LotNo = "L-7" }];
        shop.Line = shop.Line with { LotNo = "L-7", BatchId = shop.Rows[1].BatchId };
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        Assert.Contains("Lot L-7", await shop.HtmlAsync(), StringComparison.Ordinal);
        await shop.PickAsync();

        Assert.Equal((Guid?)shop.Rows[1].BatchId, shop.Taken(0).Batch);
    }

    /// <summary>The card allows lot numbers, these goods have none: any of them may go, from two batches when it must (P-4).</summary>
    [Fact]
    public async Task Goods_without_a_lot_are_not_named_though_the_product_may_have_lots()
    {
        await using var shop = new Shop { AllowsLot = true };
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.PickAsync();

        Assert.Equal((Listed.Id, 4m, (Guid?)null, (Guid?)Boxed), shop.Taken(0));
    }

    [Fact]
    public async Task A_refusal_reads_the_shelf_again_and_keeps_what_was_typed()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.TypeAsync(3);
        shop.Rows = [shop.Rows[0] with { Quantity = 1.5m }];
        shop.Line = shop.Line with { OnSuggested = 1.5m };
        shop.Answer = _ => Refused("Mal yetmiyor.") with { Available = 1.5m };

        await shop.PickAsync();

        var html = await shop.HtmlAsync();
        Assert.Contains("<b>1,5</b>", html, StringComparison.Ordinal); // the row of the shelf
        Assert.Contains("Mal yetmiyor.", html, StringComparison.Ordinal);
        Assert.Equal((3m, Listed.Id), (shop.Quantity, shop.Screen.Parts<BinPicker>().Single().Value?.Id));

        shop.Answer = null;
        await shop.PickAsync();
        Assert.Equal(shop.Sent[0].IdempotencyKey, shop.Sent[1].IdempotencyKey);
    }

    [Fact]
    public async Task A_live_change_moves_an_untouched_quantity_and_the_shelf_and_leaves_a_typed_one()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        Assert.Equal(4m, shop.Quantity);

        shop.Line = shop.Line with { Remaining = 2 };
        shop.Rows = [shop.Rows[0] with { Quantity = 7 }];
        await shop.SignalAsync(() => shop.Quantity == 2m && shop.Screen.Parts<BinRowPicker>().Single().Value is not null);
        Assert.Contains("<b>7</b>", await shop.HtmlAsync(), StringComparison.Ordinal);

        await shop.TypeAsync(1);
        shop.Line = shop.Line with { Remaining = 3 };
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Remaining == 3);
        Assert.Equal(1m, shop.Quantity);
    }

    [Fact]
    public async Task A_lost_answer_is_sent_again_as_the_same_picking_and_the_next_one_is_new()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        shop.Answer = _ => Refused("Sunucuya ulaşılamadı.") with { NoAnswer = true };
        await shop.PickAsync();

        // Its write did arrive; what the live read says must not turn the repeat into a second picking.
        shop.Line = shop.Line with { Remaining = 2, Picked = 8 };
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Remaining == 2);
        shop.Answer = null;
        await shop.PickAsync();
        Assert.Equal((shop.Sent[0].IdempotencyKey, 4m), (shop.Sent[1].IdempotencyKey, shop.Taken(1).Quantity));

        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.PickAsync();
        Assert.NotEqual(shop.Sent[1].IdempotencyKey, shop.Sent[2].IdempotencyKey);
    }

    /// <summary>
    /// The write did arrive and emptied the row that was tapped (P-22): the shelf read again would choose another row, and the
    /// repeat would be another picking. Until the outcome is known the very same request goes. A server or a gateway that
    /// failed after the write says as little as a lost connection (E-12).
    /// </summary>
    [Theory]
    [InlineData(null, "")]
    [InlineData(500, """{"title":"An error occurred while processing your request.","status":500}""")]
    [InlineData(502, "")]
    public async Task A_lost_answer_is_repeated_as_it_was_sent_though_the_tapped_row_is_gone(int? status, string body)
    {
        var failed = status is { } code ? await ApiHttpTests.AnsweredAsync((HttpStatusCode)code, body) : new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.TapAsync(shop.Rows[0]);
        await shop.TypeAsync(2);
        shop.Answer = _ => Refused(failed.ErrorText) with { NoAnswer = failed.NoAnswer };
        await shop.PickAsync();
        Assert.Contains(failed.ErrorText, await shop.HtmlAsync(), StringComparison.Ordinal);

        var tapped = shop.Rows[0];
        shop.Rows = [shop.Rows[1]];
        shop.Line = shop.Line with { Remaining = 2, Picked = 8 };
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Remaining == 2);
        Assert.Equal(tapped, shop.Screen.Parts<BinRowPicker>().Single().Value); // still what the repeat takes
        shop.Answer = null;
        await shop.PickAsync();

        Assert.Equal((tapped.BatchId, 2m), (shop.Taken(1).Batch!.Value, shop.Taken(1).Quantity));
        Assert.Equal(shop.Sent[0], shop.Sent[1] with { Lines = shop.Sent[0].Lines });
        Assert.Equal(shop.Taken(0), shop.Taken(1));
    }

    [Fact]
    public async Task What_the_user_changes_after_a_lost_answer_is_another_picking_from_the_shelf_as_it_is()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.TapAsync(shop.Rows[0]);
        shop.Answer = _ => Refused("Sunucuya ulaşılamadı.") with { NoAnswer = true };
        await shop.PickAsync();
        shop.Rows = [shop.Rows[1]];
        shop.Line = shop.Line with { Remaining = 3 };
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Remaining == 3);

        await shop.TypeAsync(1);

        Assert.Equal(shop.Rows[0], shop.Screen.Parts<BinRowPicker>().Single().Value); // read again now
        shop.Answer = null;
        await shop.PickAsync();
        Assert.NotEqual(shop.Sent[0].IdempotencyKey, shop.Sent[1].IdempotencyKey);
        Assert.Equal((Listed.Id, 1m, (Guid?)null, (Guid?)Boxed), shop.Taken(1));
    }

    /// <summary>A shelf read that is overtaken by another shelf or product never answers into the new one (P-25).</summary>
    [Fact]
    public async Task The_shelf_left_behind_no_longer_chooses_goods()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        var left = shop.Screen.Parts<BinRowPicker>().Single();
        var late = new TaskCompletionSource();
        shop.ShelfGate = late.Task;
        shop.Rows = [shop.Rows[1]];
        var reading = shop.Screen.RunAsync(left.ReloadAsync);

        shop.ShelfGate = Task.CompletedTask;
        shop.Rows = [Goods(9, 5, Open)];
        await shop.Screen.RunAsync(() => shop.Screen.Parts<BinPicker>()[0].ValueChanged.InvokeAsync(Other));
        var chosen = shop.Screen.Parts<BinRowPicker>().Single();
        Assert.NotSame(left, chosen);
        Assert.Equal(shop.Rows[0], chosen.Value);
        late.SetResult();
        await reading;

        Assert.Equal(shop.Rows[0], shop.Screen.Parts<BinRowPicker>().Single().Value);
    }

    /// <summary>Without the shelf's stock nobody knows which goods were taken there, so nothing goes out (P-26).</summary>
    [Fact]
    public async Task The_paper_form_does_not_send_a_row_whose_shelf_could_not_be_read()
    {
        await using var shop = new Shop();
        shop.OnOther = [Goods(3, 5, Open), Goods(4, 5, Boxed)];
        shop.StockFails = true;
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Toplananları gir");
        await shop.PaperBinAsync(0, Other);
        await shop.PaperQuantityAsync(0, 4);
        Assert.Contains("Raftaki mal okunamadı", await shop.HtmlAsync(), StringComparison.Ordinal);
        await shop.Screen.ClickAsync("Toplananları kaydet");
        Assert.Empty(shop.Sent);

        // Saving reads the shelf again; now it can ask which goods.
        shop.StockFails = false;
        await shop.Screen.ClickAsync("Toplananları kaydet");
        Assert.Empty(shop.Sent);
        var html = await shop.HtmlAsync();
        Assert.DoesNotContain("Raftaki mal okunamadı", html, StringComparison.Ordinal);
        Assert.Contains("Muhafazayı seçin.", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_double_tap_sends_once(bool paper)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        if (paper)
        {
            await shop.Screen.ClickAsync("Toplananları gir");
            await shop.PaperQuantityAsync(0, 4);
        }
        else
        {
            await shop.Screen.ClickAsync("Topla", first: false);
        }

        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var button = shop.Screen.Button(paper ? "Toplananları kaydet" : "Topla");
        var both = shop.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(null), button.OnClick.InvokeAsync(null)));
        gate.SetResult();
        await both;

        Assert.Single(shop.Sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Past_the_allocation_goes_the_very_form_that_was_refused(bool paper)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        if (paper)
        {
            await shop.Screen.ClickAsync("Toplananları gir");
            await shop.PaperQuantityAsync(0, 4);
        }
        else
        {
            await shop.Screen.ClickAsync("Topla", first: false);
        }

        shop.Answer = _ => Refused("Mal başka siparişe tahsisli.") with { Orders = [new AllocatedOrder(Guid.NewGuid(), "MS-000007", 2)] };
        await (paper ? shop.Screen.ClickAsync("Toplananları kaydet") : shop.PickAsync());
        shop.Answer = null;
        await shop.Screen.RunAsync(() => shop.Screen.Parts<OperationErrorBand>().Single().OnOverride.InvokeAsync());

        Assert.Equal([false, true], shop.Sent.Select(r => r.OverrideAllocation));
        Assert.Equal(shop.Taken(0), shop.Taken(1));
        Assert.NotEqual(shop.Sent[0].IdempotencyKey, shop.Sent[1].IdempotencyKey);
    }

    [Fact]
    public async Task The_paper_form_names_no_condition_for_another_shelf_that_has_only_one()
    {
        await using var shop = new Shop();
        shop.OnOther = [Goods(3, 5, Open)];
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Toplananları gir");
        await shop.PaperBinAsync(0, Other);
        await shop.PaperQuantityAsync(0, 4);

        await shop.Screen.ClickAsync("Toplananları kaydet");

        Assert.Equal((Other.Id, 4m, (Guid?)null, (Guid?)null), shop.Taken(0));
        Assert.DoesNotContain("Alınan malın muhafazası", await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_paper_form_asks_the_condition_of_another_shelf_that_has_several()
    {
        await using var shop = new Shop();
        shop.OnOther = [Goods(3, 5, Open), Goods(4, 5, Boxed)];
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Toplananları gir");
        await shop.PaperBinAsync(0, Other);
        await shop.PaperQuantityAsync(0, 4);

        await shop.Screen.ClickAsync("Toplananları kaydet");
        Assert.Empty(shop.Sent);
        Assert.Contains("Muhafazayı seçin.", await shop.HtmlAsync(), StringComparison.Ordinal);

        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Alınan malın muhafazası").ValueChanged.InvokeAsync(Open));
        await shop.Screen.ClickAsync("Toplananları kaydet");
        Assert.Equal((Other.Id, 4m, (Guid?)null, (Guid?)Open), shop.Taken(0));

        await shop.Screen.ClickAsync("Toplananları gir");
        await shop.PaperBinAsync(0, Other);
        await shop.PaperBinAsync(0, Listed); // back to the shelf of the paper
        await shop.PaperQuantityAsync(0, 1);
        await shop.Screen.ClickAsync("Toplananları kaydet");
        Assert.Equal((Listed.Id, 1m, (Guid?)null, (Guid?)Boxed), shop.Taken(1));
    }

    [Fact]
    public async Task A_refused_paper_keeps_its_rows_and_its_key()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Toplananları gir");
        await shop.PaperQuantityAsync(0, 3);
        shop.Answer = _ => Refused("Sunucuya ulaşılamadı.") with { NoAnswer = true };
        await shop.Screen.ClickAsync("Toplananları kaydet");
        Assert.Contains("Sunucuya ulaşılamadı.", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(3m, shop.Quantity);

        shop.Answer = null;
        await shop.Screen.ClickAsync("Toplananları kaydet");
        Assert.Equal((shop.Sent[0].IdempotencyKey, 3m), (shop.Sent[1].IdempotencyKey, shop.Taken(1).Quantity));
    }

    private static Refusal Refused(string text) => new(text);

    private sealed record Refusal(string Text)
    {
        public bool NoAnswer { get; init; }

        public decimal? Available { get; init; }

        public IReadOnlyList<AllocatedOrder> Orders { get; init; } = [];

        public object Result => ApiResult<PickResult>.Failed(new ApiResult { Errors = [Text], NoAnswer = NoAnswer, Available = Available, Orders = Orders });
    }

    /// <summary>A pick list of one line on a shelf with two batches, and the server behind it.</summary>
    private sealed class Shop : IAsyncDisposable
    {
        private readonly FakeLiveTransport live = new();
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root;

        public Shop()
        {
            Rows = [Goods(2, 2, Boxed), Goods(5, 3, Boxed)];
            Line = new(Guid.NewGuid(), 1, Product, "RLM-1", "6205", "SKF", Guid.NewGuid(), "Adet", Boxed, "Kutulu", Rows[0].BatchId, Rows[0].ReceiptDate, null,
                Listed.Id, Listed.Code, Listed.Code, 10, 6, 4, 5, [], []);
            Screen = ComponentRenderer.CreateFor([PickListPermissions.View, PickListPermissions.Execute], services =>
            {
                services.AddSingleton<ILiveTransport>(live);
                services.AddSingleton(Fake.Of<IPickingClient>(PickingAsync));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, args) => Task.FromResult<object>(name switch
                {
                    nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success(
                        [new(Boxed, "Kutulu", 1, true, false, true), new(Open, "Açık", 2, false, false, true)]),
                    nameof(IInventoryClient.ResolveBinAsync) => ApiResult<BinInfo>.Success(((string)args[0]!).EndsWith("AC05", StringComparison.Ordinal) ? Other : Listed),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(
                    ApiResult<ProductStockForm>.Success(new(Product, "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, AllowsLot)))));
                services.AddSingleton(Fake.Of<ISearchClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IStockClient>(async (name, _) => name switch
                {
                    nameof(IStockClient.GetBinContentsAsync) => await ShelfAsync(),
                    nameof(IStockClient.GetProductStockAsync) when StockFails => ApiResult<ProductStockDetail>.Failed(["Sunucuya ulaşılamadı."]),
                    nameof(IStockClient.GetProductStockAsync) => ApiResult<ProductStockDetail>.Success(new ProductStockDetail(Product, new ProductStockLevels(Product, []),
                        [.. Rows.Select(r => Stock(r, Listed)), .. OnOther.Select(r => Stock(r, Other))])),
                    _ => throw new NotSupportedException(name),
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        public PickListLineInfo Line { get; set; }

        /// <summary>What the list's shelf holds of the product.</summary>
        public IReadOnlyList<BinContentRow> Rows { get; set; }

        /// <summary>What the other shelf holds of it.</summary>
        public IReadOnlyList<BinContentRow> OnOther { get; set; } = [];

        public List<PickRequest> Sent { get; } = [];

        /// <summary>What a picking is refused with; null writes it.</summary>
        public Func<PickRequest, Refusal>? Answer { get; set; }

        public Task Gate { get; set; } = Task.CompletedTask;

        /// <summary>Holds a reading of the shelf; the rows are those of when it was asked.</summary>
        public Task ShelfGate { get; set; } = Task.CompletedTask;

        public bool AllowsLot { get; init; }

        public bool StockFails { get; set; }

        /// <summary>The list as the server gave it last.</summary>
        public PickListDetail? Shown { get; private set; }

        public decimal? Quantity => Screen.Parts<QuantityField>()[0].Quantity;

        public (Guid Bin, decimal Quantity, Guid? Batch, Guid? Condition) Taken(int send)
        {
            var line = Assert.Single(Sent[send].Lines!);
            return (line.FromBinId, line.Quantity, line.BatchId, line.ConditionId);
        }

        private static ProductStockRow Stock(BinContentRow row, BinInfo bin) =>
            new(Branch, bin.Id, bin.Code, bin.Kind, row.BatchId, row.ReceiptDate, row.ConditionId, row.Quantity, row.Document);

        private async Task<object> ShelfAsync()
        {
            var rows = Rows;
            await ShelfGate;
            return ApiResult<BinContents>.Success(new BinContents(Listed, rows.Count, rows));
        }

        private PickListDetail List() => new(
            new PickListItem(Guid.Empty, "TL-000007", Branch, "DEPO", new DocumentRef(DocumentKind.CustomerOrder, Order), "MS-000042", "Çelik Makina", null,
                OrderPriority.Normal, DateTimeOffset.UnixEpoch, "Depo", true, null, null, null, 1, 10, 0, Line.Remaining, null), [Line], true);

        private async Task<object> PickingAsync(string name, object?[] args)
        {
            if (name == nameof(IPickingClient.GetAsync))
            {
                Shown = List();
                return ApiResult<PickListDetail>.Success(Shown);
            }

            Assert.Equal(nameof(IPickingClient.PickAsync), name);
            var request = (PickRequest)args[1]!;
            Sent.Add(request);
            await Gate;
            return Answer?.Invoke(request).Result
                ?? ApiResult<PickResult>.Success(new PickResult(List(), new StockOperationResult(Guid.NewGuid(), false, [])));
        }

        public async Task OpenAsync() => root = await Screen.ShowAsync<PickListDetailPage>(new() { [nameof(PickListDetailPage.Id)] = Guid.Empty });

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task PickAsync() => Screen.ClickAsync("Topla");

        public Task TypeAsync(decimal quantity) => PaperQuantityAsync(0, quantity);

        public Task PaperQuantityAsync(int row, decimal quantity) => Screen.RunAsync(() => Screen.Parts<QuantityField>()[row].QuantityChanged.InvokeAsync(quantity));

        public Task PaperBinAsync(int row, BinInfo bin) => Screen.RunAsync(() => Screen.Parts<BinPicker>()[row].ValueChanged.InvokeAsync(bin));

        /// <summary>Taps a goods row of the shelf, told by its receipt date.</summary>
        public Task TapAsync(BinContentRow row) => Screen.TapAsync(OperationTexts.Date(row.ReceiptDate));

        /// <summary>Another device changed the stock; waits until the screen has followed.</summary>
        public async Task SignalAsync(Func<bool> followed)
        {
            live.Send(new LiveSignal(LiveTopic.Stock, [Product], [], [Branch], Guid.NewGuid()));
            for (var i = 0; i < 100 && !await SeenAsync(); i++)
            {
                await Task.Delay(50);
            }

            Assert.True(await SeenAsync(), "The screen did not follow the signal.");

            async Task<bool> SeenAsync()
            {
                var seen = false;
                await Screen.RunAsync(() =>
                {
                    seen = followed();
                    return Task.CompletedTask;
                });
                return seen;
            }
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
