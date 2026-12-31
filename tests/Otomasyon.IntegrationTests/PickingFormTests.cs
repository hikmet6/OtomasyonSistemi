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

    /// <summary>The label of the shelf in the box is read once more: each reading brings the shelf's version as an array of its own.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_shelf_read_again_keeps_the_tapped_goods_and_what_was_sent(bool lost)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.TapAsync(shop.Rows[1]);
        await shop.TypeAsync(2);
        if (lost)
        {
            shop.Answer = _ => Refused("Sunucuya ulaşılamadı.") with { NoAnswer = true };
            await shop.PickAsync();
            shop.Answer = null;
        }

        await shop.Screen.RunAsync(() => shop.Screen.Parts<BinPicker>().Single().ResolveAsync(BinLabel.Format("DEPO", "AA01")));
        await shop.PickAsync();

        Assert.Equal((Listed.Id, 2m, (Guid?)shop.Rows[1].BatchId, (Guid?)Boxed), shop.Taken(shop.Sent.Count - 1));
        Assert.Equal(lost ? 2 : 1, shop.Sent.Count);
        Assert.Single(shop.Sent.Select(s => s.IdempotencyKey).Distinct());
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

    /// <summary>T2-05, K10: "Bulunamadı" of a line leaves what is typed for another one, and so does the live read after it.</summary>
    [Fact]
    public async Task What_is_typed_stays_when_another_line_is_marked_as_not_found()
    {
        await using var shop = new Shop { Above = Shop.LineOn(Other) };
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.Screen.TypeAsync("Miktar", "3");

        await shop.MarkAsync(aboveLine: true);
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Misses.Count == 1);

        Assert.Equal(new MarkMissingRequest(null, shop.Above!.Id, Other.Id, Boxed, shop.Above.BatchId), Assert.Single(shop.Marks) with { IdempotencyKey = null });
        Assert.Contains("AC05 rafında 7203 B bulunamadı mı? Kalan 5 Adet.", Assert.Single(shop.Questions), StringComparison.Ordinal);
        Assert.Contains("stok değişmez", shop.Questions[0], StringComparison.Ordinal);
        Assert.Equal((3m, Listed.Id), (shop.Quantity, shop.Screen.Parts<BinPicker>().Single().Value?.Id));
        await shop.PickAsync();
        Assert.Equal((Listed.Id, 3m, (Guid?)null, (Guid?)Boxed), shop.Taken(0));
    }

    [Fact]
    public async Task Marking_the_shelf_in_the_box_empties_the_box_and_keeps_the_other_lines_product_and_quantity()
    {
        await using var shop = new Shop { Above = Shop.LineOn(Listed) };
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.Screen.TypeAsync("Miktar", "3");

        await shop.MarkAsync(aboveLine: true);

        Assert.Null(shop.Screen.Parts<BinPicker>().Single().Value);
        Assert.Equal((3m, Product), (shop.Quantity, shop.Screen.Parts<ProductPicker>().Single().Value?.ProductId));
        Assert.True(shop.Screen.Button("Topla").Disabled);

        await shop.Screen.RunAsync(() => shop.Screen.Parts<BinPicker>().Single().ValueChanged.InvokeAsync(Other));
        await shop.PickAsync();
        Assert.Equal((Other.Id, 3m), (shop.Taken(0).Bin, shop.Taken(0).Quantity));
    }

    [Fact]
    public async Task The_panel_marks_its_own_line_and_shelf_and_is_ready_for_the_next()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        Assert.Single(shop.Screen.Buttons("Bulunamadı")); // the line's own; the panel has no line yet
        await shop.Screen.ClickAsync("Topla", first: false);
        Assert.Equal(2, shop.Screen.Buttons("Bulunamadı").Count);

        await shop.Screen.ClickAsync("Bulunamadı");

        Assert.Equal((shop.Line.Id, Listed.Id, Boxed), (shop.Marks[0].LineId, shop.Marks[0].BinId, shop.Marks[0].ConditionId));
        Assert.Null(shop.Screen.Parts<BinPicker>().Single().Value);
        Assert.Empty(shop.Screen.Parts<QuantityField>());
        Assert.Contains("Bulunamadı · AA01", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(shop.Sent);
    }

    /// <summary>T2-10, K6: the panel offers it at Gelenler too, and not at another area.</summary>
    [Theory]
    [InlineData(BinKind.Incoming, true)]
    [InlineData(BinKind.Damaged, false)]
    public async Task The_panel_marks_a_line_at_Gelenler(BinKind place, bool offered)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        var area = Listed with { Id = Guid.NewGuid(), Kind = place, Code = BinAreas.CodeOf(place) };
        await shop.Screen.RunAsync(() => shop.Screen.Parts<BinPicker>().Single().ValueChanged.InvokeAsync(area));
        Assert.Equal(offered ? 2 : 1, shop.Screen.Buttons("Bulunamadı").Count);
        if (!offered)
        {
            return;
        }

        await shop.Screen.ClickAsync("Bulunamadı");

        Assert.StartsWith("Gelenler'de 6205 bulunamadı mı?", Assert.Single(shop.Questions), StringComparison.Ordinal);
        Assert.Equal((shop.Line.Id, area.Id), (Assert.Single(shop.Marks).LineId, shop.Marks[0].BinId));
    }

    [Fact]
    public async Task A_mark_nobody_confirmed_is_not_sent()
    {
        await using var shop = new Shop { Says = null };
        await shop.OpenAsync();
        await shop.MarkAsync();

        Assert.Single(shop.Questions);
        Assert.Empty(shop.Marks);
    }

    /// <summary>
    /// The answer of a mark is lost and the list is read again meanwhile, now with the goods of another batch: pressing again
    /// sends the very same mark, so the server finds its own (T2-04's lesson E-12).
    /// </summary>
    [Theory]
    [InlineData(null, "")]
    [InlineData(500, """{"title":"An error occurred while processing your request.","status":500}""")]
    [InlineData(502, "")]
    public async Task A_mark_whose_answer_was_lost_is_repeated_as_it_was_sent(int? status, string body)
    {
        var failed = status is { } code ? await ApiHttpTests.AnsweredAsync((HttpStatusCode)code, body) : new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.MarkAnswer = _ => failed;
        await shop.MarkAsync();

        shop.Line = shop.Line with { Remaining = 3, BatchId = Guid.NewGuid() };
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Remaining == 3);
        shop.MarkAnswer = null;
        await shop.MarkAsync();
        Assert.NotNull(shop.Marks[0].IdempotencyKey);
        Assert.Equal(shop.Marks[0], shop.Marks[1]);

        await shop.Screen.ClickAsync("Geri al");
        Assert.Equal(shop.Withdrawn, [shop.Line.Misses[0].Id]);
        shop.Line = shop.Line with { Misses = [], SuggestedCountPending = false, SuggestedSetAside = false };
        await shop.SignalAsync(() => shop.Screen.Buttons("Bulunamadı").Count == 1);
        await shop.MarkAsync();
        Assert.NotEqual(shop.Marks[1].IdempotencyKey, shop.Marks[2].IdempotencyKey); // marked anew, not repeated
    }

    /// <summary>
    /// The browser check of T2-05 (B-3): the server wrote the mark, the answer was lost, and the live read had already sent the
    /// line to another shelf. The list shows the mark, so it succeeded; the next tap asks about the other shelf as a new mark.
    /// </summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(null, false)]
    [InlineData(502, true)]
    [InlineData(502, false)]
    public async Task A_lost_mark_the_list_shows_is_a_success_whichever_came_first(int? status, bool readFirst)
    {
        var failed = await LostAsync(status);
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false); // the panel is on the marked shelf
        shop.MarkAnswer = _ => failed;
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var marking = shop.MarkAsync();
        var written = Shop.MovedTo(Other, Shop.Marked(shop.Line));
        if (readFirst)
        {
            shop.Line = written;
            await shop.SignalAsync(() => shop.Shown!.Lines[0].Misses.Count == 1);
        }

        gate.SetResult();
        await marking;
        if (!readFirst)
        {
            Assert.Equal([failed.ErrorText], shop.Said);
            shop.Line = written;
            await shop.SignalAsync(() => shop.Shown!.Lines[0].Misses.Count == 1);
        }

        Assert.Equal(["AA01 rafı sayım listesinde."], shop.Said); // the failure is gone
        Assert.Null(shop.Screen.Parts<BinPicker>().Single().Value); // and the panel no longer offers the shelf (P-2)
        Assert.Empty(shop.Screen.Parts<QuantityField>());
        Assert.Single(shop.Marks);

        shop.MarkAnswer = null;
        await shop.MarkAsync();
        Assert.Contains("AC05 rafında", shop.Questions[1], StringComparison.Ordinal);
        Assert.Equal(Other.Id, shop.Marks[1].BinId);
        Assert.NotEqual(shop.Marks[0].IdempotencyKey, shop.Marks[1].IdempotencyKey);
    }

    /// <summary>
    /// The list says nothing of the lost mark but names another shelf for the line: a tap sends what the worker confirmed, never
    /// the other shelf, until it is answered, given up or another line is marked (B-3).
    /// </summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(null, false)]
    [InlineData(502, true)]
    [InlineData(502, false)]
    public async Task A_lost_mark_is_sent_again_as_confirmed_though_the_line_goes_elsewhere_now(int? status, bool readFirst)
    {
        var failed = await LostAsync(status);
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.MarkAnswer = _ => failed;
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var marking = shop.MarkAsync();
        var elsewhere = Shop.MovedTo(Other, shop.Line);
        if (readFirst)
        {
            shop.Line = elsewhere;
            await shop.SignalAsync(() => shop.Shown!.Lines[0].Current.Count == 1);
        }

        gate.SetResult();
        await marking;
        if (!readFirst)
        {
            shop.Line = elsewhere;
            await shop.SignalAsync(() => shop.Shown!.Lines[0].Current.Count == 1);
        }

        Assert.Equal([failed.ErrorText], shop.Said);
        await shop.MarkAsync(); // lost again
        shop.MarkAnswer = null;
        await shop.MarkAsync();

        Assert.All(shop.Questions.Skip(1), q => Assert.Contains("AA01", q, StringComparison.Ordinal));
        Assert.All(shop.Questions, q => Assert.DoesNotContain("AC05", q, StringComparison.Ordinal));
        Assert.Equal((3, Listed.Id), (shop.Marks.Count, shop.Marks[0].BinId));
        Assert.Single(shop.Marks.Distinct());
        Assert.Equal(["AA01 rafı sayım listesinde."], shop.Said);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lost_mark_is_forgotten_when_it_is_given_up_or_another_line_is_marked(bool givenUp)
    {
        await using var shop = new Shop { Above = Shop.LineOn(Listed) };
        await shop.OpenAsync();
        shop.MarkAnswer = _ => new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await shop.MarkAsync();
        shop.Line = Shop.MovedTo(Other, shop.Line);
        await shop.SignalAsync(() => shop.Shown!.Lines[^1].Current.Count == 1);
        shop.MarkAnswer = null;
        shop.Says = givenUp ? null : true;
        await shop.MarkAsync(aboveLine: !givenUp);
        shop.Says = true;
        await shop.MarkAsync();

        Assert.Contains("AC05 rafında 6205 bulunamadı mı?", shop.Questions[^1], StringComparison.Ordinal);
        Assert.Equal((shop.Line.Id, Other.Id), (shop.Marks[^1].LineId, shop.Marks[^1].BinId));
        Assert.Equal(givenUp ? 2 : 3, shop.Marks.Count);
    }

    /// <summary>
    /// Goods taken from the very shelf since the mark was lost: they were found, so the mark is not asked for again and the
    /// next one is about the shelf the line goes to now (P-12).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_mark_is_forgotten_once_its_line_is_picked_from_its_shelf(bool paper)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.MarkAnswer = _ => new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await shop.MarkAsync();
        shop.MarkAnswer = null;

        await PickTwoAsync(shop, paper, Shop.MovedTo(Other, shop.Line with { Remaining = 2 }));
        await shop.MarkAsync();

        Assert.StartsWith("AC05 rafında 6205 bulunamadı mı?", shop.Questions[^1], StringComparison.Ordinal);
        Assert.Equal((2, Other.Id), (shop.Marks.Count, shop.Marks[^1].BinId));
        Assert.NotEqual(shop.Marks[0].IdempotencyKey, shop.Marks[1].IdempotencyKey);
    }

    /// <summary>The list that comes with the picking shows the mark: it was written, so it is said and not dropped in silence.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_mark_that_a_pickings_list_shows_is_a_success(bool paper)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.MarkAnswer = _ => new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await shop.MarkAsync();

        await PickTwoAsync(shop, paper, Shop.Marked(shop.Line with { Remaining = 2 }));

        Assert.Contains("AA01 rafı sayım listesinde.", shop.Said);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", shop.Said);
    }

    /// <summary>A picking from another shelf says nothing of the marked one.</summary>
    [Fact]
    public async Task A_lost_mark_stays_when_its_line_is_picked_from_another_shelf()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.MarkAnswer = _ => new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await shop.MarkAsync();
        shop.MarkAnswer = null;

        await PickTwoAsync(shop, paper: false, Shop.MovedTo(Other, shop.Line with { Remaining = 2 }), Other);
        Assert.Equal(Other.Id, shop.Taken(0).Bin);
        await shop.MarkAsync();

        Assert.StartsWith("AA01 rafında 6205 için", shop.Questions[^1], StringComparison.Ordinal);
        Assert.Equal(shop.Marks[0], shop.Marks[1]);
    }

    /// <summary>Two of the line are taken, by the panel or by the paper form; <paramref name="after"/> is the line in the answer.</summary>
    private static async Task PickTwoAsync(Shop shop, bool paper, PickListLineInfo after, BinInfo? from = null)
    {
        await shop.Screen.ClickAsync(paper ? "Toplananları gir" : "Topla", first: paper);
        if (from is not null)
        {
            await shop.PaperBinAsync(0, from);
        }

        await shop.TypeAsync(2);
        shop.Line = after;
        await (paper ? shop.Screen.ClickAsync("Toplananları kaydet") : shop.PickAsync());
        Assert.Single(shop.Sent);
    }

    /// <summary>
    /// What was found and typed but not taken yet would be lost with the mark, and the mark would say that nothing was there
    /// (P-1). A quantity that only came ready says nothing, and neither does an emptied box.
    /// </summary>
    [Fact]
    public async Task A_quantity_typed_for_the_same_line_and_shelf_is_taken_first()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.Screen.TypeAsync("Miktar", "2");

        await shop.MarkAsync();
        await shop.Screen.ClickAsync("Bulunamadı"); // the panel's own

        Assert.Empty(shop.Questions);
        Assert.Empty(shop.Marks);
        Assert.All(shop.Said, s => Assert.Equal("Kutuda 2 Adet yazılı. Aldıysanız önce Topla'ya basın; almadıysanız kutuyu temizleyin.", s));
        Assert.NotEmpty(shop.Said);
        Assert.Equal((2m, Listed.Id), (shop.Quantity, shop.Screen.Parts<BinPicker>().Single().Value?.Id));

        await shop.Screen.TypeAsync("Miktar", "");
        await shop.MarkAsync();
        Assert.Single(shop.Marks);
    }

    /// <summary>Another device marked the line's shelf while a quantity is typed: nothing is thrown away, and it is said (P-2).</summary>
    [Fact]
    public async Task Another_devices_mark_of_the_panels_shelf_is_said_and_keeps_what_is_typed()
    {
        const string note = "Bu raf bu satır için Bulunamadı işaretli; sayım bekliyor.";
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.Screen.TypeAsync("Miktar", "3");
        Assert.DoesNotContain(note, await shop.HtmlAsync(), StringComparison.Ordinal);

        shop.Line = Shop.MovedTo(Other, Shop.Marked(shop.Line));
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Misses.Count == 1);

        Assert.Contains(note, await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal((3m, Listed.Id), (shop.Quantity, shop.Screen.Parts<BinPicker>().Single().Value?.Id));
        Assert.Empty(shop.Said);
    }

    /// <summary>The live read that confirms a lost mark leaves a picking that may have been written, and a quantity typed since, alone (P-2).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lost_mark_that_is_confirmed_leaves_a_picking_under_way(bool sent)
    {
        await using var shop = new Shop { Above = Shop.LineOn(Listed) };
        await shop.OpenAsync();
        shop.MarkAnswer = _ => new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await shop.MarkAsync(aboveLine: !sent);
        await shop.Screen.ClickAsync("Topla", first: false);
        await shop.Screen.TypeAsync("Miktar", "3");
        if (sent)
        {
            shop.Answer = _ => Refused("Sunucuya ulaşılamadı.") with { NoAnswer = true };
            await shop.PickAsync();
        }

        (shop.Above, shop.Line) = sent ? (shop.Above, Shop.Marked(shop.Line)) : (Shop.Marked(shop.Above!), shop.Line);
        await shop.SignalAsync(() => shop.Shown!.Lines.Any(l => l.Misses.Count == 1));

        Assert.Equal(3m, shop.Quantity);
        Assert.Equal(sent ? Listed.Id : null, shop.Screen.Parts<BinPicker>().Single().Value?.Id);
        if (sent)
        {
            shop.Answer = null;
            await shop.PickAsync();
            Assert.Equal(shop.Sent[0], shop.Sent[1] with { Lines = shop.Sent[0].Lines });
            Assert.Equal(shop.Taken(0), shop.Taken(1));
        }
    }

    /// <summary>The repeated mark was found by the server, but it stands no more (P-3): that is said, and the next one is a new mark.</summary>
    [Theory]
    [InlineData(false, "AA01: işaret geri alınmış. Mal hâlâ yoksa yeniden işaretleyin.")]
    [InlineData(true, "AA01: işaret artık açık değil, sayıldı (SAY-000012). Mal hâlâ yoksa yeniden işaretleyin.")]
    public async Task A_repeated_mark_that_stands_no_more_is_not_called_a_success(bool counted, string said)
    {
        await using var shop = new Shop();
        var older = Shop.Marked(shop.Line).Misses[0] with { IsTaskOpen = false, CloseKind = CountTaskCloseKind.Counted, CountCode = "SAY-000001" };
        shop.Line = shop.Line with { Misses = [older] };
        await shop.OpenAsync();
        shop.MarkAnswer = _ => new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await shop.MarkAsync();
        shop.MarkAnswer = null;
        shop.Written = line => line with { Misses = counted ? [older, older with { Id = Guid.NewGuid(), CountCode = "SAY-000012" }] : [older] };
        await shop.MarkAsync();

        Assert.Equal([said], shop.Said);
        Assert.Equal(shop.Marks[0], shop.Marks[1]);
        shop.Written = Shop.Marked;
        await shop.MarkAsync();
        Assert.NotEqual(shop.Marks[1].IdempotencyKey, shop.Marks[2].IdempotencyKey);
        Assert.Equal("AA01 rafı sayım listesinde.", shop.Said[^1]);
    }

    /// <summary>A count that closes a shelf's task is told by the counts alone; the open list follows it (P-5).</summary>
    [Fact]
    public async Task The_open_list_follows_a_signal_of_the_counts()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.Line = shop.Line with { Remaining = 3 };

        await shop.SignalAsync(() => shop.Shown!.Lines[0].Remaining == 3, new LiveSignal(LiveTopic.Counts, [], [], [], Guid.NewGuid()));
    }

    /// <summary>The mark had arrived: the list read again shows it, and what is marked after its withdrawal is another mark.</summary>
    [Fact]
    public async Task A_lost_mark_that_the_list_shows_is_done()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.MarkAnswer = _ => new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        await shop.MarkAsync();
        var before = shop.Line;
        shop.Line = Shop.Marked(before);
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Misses.Count == 1);
        Assert.Empty(shop.Screen.Buttons("Bulunamadı")); // the line has no other shelf now

        shop.Line = before;
        await shop.SignalAsync(() => shop.Shown!.Lines[0].Misses.Count == 0);
        shop.MarkAnswer = null;
        await shop.MarkAsync();
        Assert.NotEqual(shop.Marks[0].IdempotencyKey, shop.Marks[1].IdempotencyKey);
    }

    /// <summary>A picking that waits to be repeated stays whole while a line of the same shelf is marked: it may have been written.</summary>
    [Fact]
    public async Task A_mark_does_not_touch_a_picking_whose_answer_was_lost()
    {
        await using var shop = new Shop { Above = Shop.LineOn(Listed) };
        await shop.OpenAsync();
        await shop.Screen.ClickAsync("Topla", first: false);
        shop.Answer = _ => Refused("Sunucuya ulaşılamadı.") with { NoAnswer = true };
        await shop.PickAsync();

        await shop.MarkAsync(aboveLine: true);
        shop.Answer = null;
        await shop.PickAsync();

        Assert.Equal(shop.Sent[0].IdempotencyKey, shop.Sent[1].IdempotencyKey);
        Assert.Equal(shop.Taken(0), shop.Taken(1));
    }

    [Fact]
    public async Task A_double_tap_on_not_found_asks_and_sends_once()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var button = shop.Screen.Button("Bulunamadı");
        var both = shop.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(null), button.OnClick.InvokeAsync(null)));
        gate.SetResult();
        await both;

        Assert.Single(shop.Questions);
        Assert.Single(shop.Marks);
    }

    /// <summary>Without their names every row of the shelf would be "Belirtilmemiş".</summary>
    [Fact]
    public async Task Conditions_that_could_not_be_read_are_said_beside_the_form()
    {
        await using var shop = new Shop { ConditionsFail = true };
        await shop.OpenAsync();

        Assert.Equal(2, (await shop.HtmlAsync()).Split("Muhafaza durumları okunamadı: Bağlantı yok.").Length);
    }

    private static Refusal Refused(string text) => new(text);

    /// <summary>A cut connection, or a gateway that answered for the server.</summary>
    private static async Task<ApiResult> LostAsync(int? status) => status is { } code
        ? await ApiHttpTests.AnsweredAsync((HttpStatusCode)code, string.Empty)
        : new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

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
                    nameof(IInventoryClient.GetStorageConditionsAsync) => ConditionsFail ? ApiResult<IReadOnlyList<StorageConditionInfo>>.Failed(["Bağlantı yok."]) : ApiResult<IReadOnlyList<StorageConditionInfo>>.Success(
                        [new(Boxed, "Kutulu", 1, true, false, true), new(Open, "Açık", 2, false, false, true)]),
                    nameof(IInventoryClient.ResolveBinAsync) => ApiResult<BinInfo>.Success(
                        (((string)args[0]!).EndsWith("AC05", StringComparison.Ordinal) ? Other : Listed) with { RowVersion = [1, 2, 3, 4, 5, 6, 7, 8] }),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(
                    ApiResult<ProductStockForm>.Success(new(Product, "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, AllowsLot)))));
                services.AddSingleton(Fake.Of<IDialogService>(async (_, args) =>
                {
                    Questions.Add((string)args[1]!);
                    await Gate;
                    return Says!;
                }));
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

        public bool ConditionsFail { get; init; }

        public PickListLineInfo Line { get; set; }

        /// <summary>A line of another product above it; none at first.</summary>
        public PickListLineInfo? Above { get; set; }

        public List<MarkMissingRequest> Marks { get; } = [];

        public List<Guid> Withdrawn { get; } = [];

        /// <summary>What a mark is refused with; null writes it.</summary>
        public Func<MarkMissingRequest, ApiResult>? MarkAnswer { get; set; }

        /// <summary>What the questions asked.</summary>
        public List<string> Questions { get; } = [];

        /// <summary>What the user answers to a question: null is "Vazgeç".</summary>
        public bool? Says { get; set; } = true;

        /// <summary>What the page has said and still shows below, the oldest first.</summary>
        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        /// <summary>What a written mark makes of its line.</summary>
        public Func<PickListLineInfo, PickListLineInfo> Written { get; set; } = Marked;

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
                OrderPriority.Normal, DateTimeOffset.UnixEpoch, "Depo", true, null, null, null, 1, 10, 0, Line.Remaining, null), Above is { } above ? [above, Line] : [Line], true);

        public static PickListLineInfo LineOn(BinInfo bin) => new(Guid.NewGuid(), 2, Guid.NewGuid(), "RLM-2", "7203 B", "SKF", Guid.NewGuid(), "Adet", Boxed, "Kutulu",
            Guid.NewGuid(), new DateOnly(2026, 11, 4), null, bin.Id, bin.Code, bin.Code, 5, 0, 5, 9, [], []);

        /// <summary>The line as the server gives it once its suggested shelf was marked and nothing lies elsewhere.</summary>
        public static PickListLineInfo Marked(PickListLineInfo line) => line with
        {
            Misses = [new ShelfMissInfo(Guid.NewGuid(), line.SuggestedBinId!.Value, line.SuggestedBinCode!, false, line.Remaining, DateTimeOffset.UnixEpoch, "Ayşe", true)],
            SuggestedCountPending = true,
            SuggestedSetAside = true,
        };

        /// <summary>The line as the server sends it to another shelf for all that is left.</summary>
        public static PickListLineInfo MovedTo(BinInfo bin, PickListLineInfo line) => line with
        {
            OnSuggested = 0,
            Current = [new PickPlace(bin.Id, bin.Code, Guid.NewGuid(), new DateOnly(2026, 11, 6), null, Boxed, "Kutulu", line.Remaining, 9)],
        };

        /// <summary>"Bulunamadı" of the line's own row (the last), or of the line above it.</summary>
        public Task MarkAsync(bool aboveLine = false)
        {
            var button = Screen.Buttons("Bulunamadı")[^(aboveLine ? 2 : 1)];
            Assert.False(button.Disabled);
            return Screen.RunAsync(() => button.OnClick.InvokeAsync(null));
        }

        private async Task<object> PickingAsync(string name, object?[] args)
        {
            if (name == nameof(IPickingClient.GetAsync))
            {
                Shown = List();
                return ApiResult<PickListDetail>.Success(Shown);
            }

            if (name == nameof(IPickingClient.MarkMissingAsync))
            {
                var mark = (MarkMissingRequest)args[1]!;
                Marks.Add(mark);
                await Gate;
                if (MarkAnswer?.Invoke(mark) is { } refused)
                {
                    return ApiResult<PickListDetail>.Failed(refused);
                }

                (Above, Line) = (Above?.Id == mark.LineId ? Written(Above) : Above, Line.Id == mark.LineId ? Written(Line) : Line);
                return ApiResult<PickListDetail>.Success(List());
            }

            if (name == nameof(IPickingClient.WithdrawMissAsync))
            {
                Withdrawn.Add((Guid)args[1]!);
                return ApiResult<PickListDetail>.Success(List());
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
        public async Task SignalAsync(Func<bool> followed, LiveSignal? signal = null)
        {
            live.Send(signal ?? new LiveSignal(LiveTopic.Stock, [Product], [], [Branch], Guid.NewGuid()));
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
