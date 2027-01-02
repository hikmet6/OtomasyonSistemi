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
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A form sent before the page had read everything, whose answer was lost: what comes afterwards may not change it, or it would go again
/// under another key and be written twice. And what is read again takes nothing away that the user typed or scanned (SOLID-11 web review).
/// </summary>
public sealed class LateAnswerTests
{
    private const string Again = "Yeniden dene";
    private const string ShelfBox = "Raf kodu ya da etiket";

    /// <summary>What a form says of a post without an answer.</summary>
    private const string Lost = "Sunucu yanıt vermedi.";

    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly StorageConditionInfo Boxed = new(Guid.NewGuid(), "Kutulu", 1, true, false, true);
    private static readonly Guid Batch = Guid.NewGuid();
    private static readonly StorageConditionInfo Open = new(Guid.NewGuid(), "Açık", 2, false, false, true);
    private static readonly BinInfo DepotShelf = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo OtherDepotShelf = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA02", null, true, true);
    private static readonly BinInfo ShopShelf = new(Guid.NewGuid(), Shop, "MGZ", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo DepotDamaged = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
    private static readonly BinInfo ShopDamaged = new(Guid.NewGuid(), Shop, "MGZ", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
    private static readonly ProductStockForm Tracked = new(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false);

    /// <summary>The forms that are emptied when another location is chosen: the box of their shelf and their button.</summary>
    private static readonly Dictionary<Type, (string Box, string Save)> Emptied = new()
    {
        [typeof(StockMovePage)] = ("Kaynak raf", "Taşı"), [typeof(ConditionChangePage)] = ("Raf", "Durumu değiştir"), [typeof(DamagedPage)] = ("Kaynak raf", "Hasarlıya al"),
    };

    public static MatrixTheoryData<Type, string> WaitingForms => new(Emptied.Keys, ["nothing", "shelves came", "typed", "saved", "lost"]);

    public static MatrixTheoryData<Type, string> FormsNotInDoubt => new(Emptied.Keys, ["refused", "changed"]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_entry_sent_before_the_shelves_came_is_sent_again_as_it_was(bool answeredLast)
    {
        await using var desk = new Desk();
        var (shelves, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Conditions, desk.Shelves, desk.Written) = (new TaskCompletionSource(), shelves.Task, answer.Task);
        var root = await desk.BeginAsync<StockEntryPage>();
        await desk.ChooseProductAsync(Tracked);
        desk.Conditions.SetResult(); // the conditions come after the product, the shelves are slow
        while (desk.Screen.Button("Kaydet").Disabled)
        {
            // Whatever is typed draws the page again, now with its location.
            await desk.Screen.TypeAsync("Fatura / irsaliye no ya da not", "F-1").WaitAsync(TestContext.Current.CancellationToken);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        var press = desk.Screen.ClickAsync("Kaydet");
        foreach (var comes in answeredLast ? new[] { shelves, answer } : [answer, shelves])
        {
            comes.SetResult();
            await (comes == answer ? press : root.QuiescenceTask);
        }

        await desk.Screen.ClickAsync("Kaydet");
        SentTheSame(desk);
        Assert.Equal(Boxed.Id, desk.Sent[0].Lines[0].ToConditionId);
    }

    /// <summary>A location chosen while the page still asks for the device's is the user's: the later answer does not take its place.</summary>
    [Fact]
    public async Task An_entry_sent_for_a_chosen_location_does_not_move_to_the_one_of_the_device()
    {
        await using var desk = new Desk();
        var device = new TaskCompletionSource();
        desk.Device = device.Task;
        var root = await desk.BeginAsync<StockEntryPage>();
        await desk.ChooseLocationAsync(Shop);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.ClickAsync("Kaydet");

        device.SetResult();
        await root.QuiescenceTask;
        await desk.Screen.ClickAsync("Kaydet");

        SentTheSame(desk);
        Assert.Equal((Shop, Shop), (desk.Sent[0].BranchId, desk.Location));
    }

    /// <summary>The only row of a shelf comes chosen, but not into a form that was sent without it.</summary>
    [Theory]
    [InlineData(typeof(StockMovePage), "Kaynak raf", "Taşı")]
    [InlineData(typeof(ConditionChangePage), "Raf", "Durumu değiştir")]
    public async Task Goods_sent_before_the_rows_of_the_shelf_came_are_sent_again_as_they_were(Type page, string box, string save)
    {
        await using var desk = new Desk();
        var rows = new TaskCompletionSource();
        desk.Rows = rows.Task;
        await desk.OpenAsync(page);
        await desk.ChooseProductAsync(Tracked);
        var reading = desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("AA01"));
        await desk.UntilAsync(() => desk.Picker(box).Value is not null);
        await desk.Screen.ClickAsync(save);

        rows.SetResult();
        await reading;
        await desk.Screen.ClickAsync(save);

        SentTheSame(desk);
        Assert.Null(desk.Sent[0].Lines[0].FromBatchId);
    }

    /// <summary>Not sent yet, or on another shelf chosen after a lost answer, the only row comes chosen as ever.</summary>
    [Fact]
    public async Task The_only_row_of_a_shelf_still_comes_chosen()
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(StockMovePage));
        await desk.Screen.RunAsync(() => desk.Picker("Kaynak raf").ResolveAsync("AA01"));
        await desk.Screen.ClickAsync("Taşı");
        await desk.Screen.RunAsync(() => desk.Picker("Kaynak raf").ResolveAsync("AA02"));
        await desk.Screen.ClickAsync("Taşı");

        Assert.Equal([(DepotShelf.Id, true), (OtherDepotShelf.Id, true)], desk.Sent.Select(s => (s.Lines[0].FromBinId!.Value, s.Lines[0].FromBatchId is not null)));
        Assert.NotEqual(desk.Sent[0].IdempotencyKey, desk.Sent[1].IdempotencyKey);
    }

    /// <summary>The reasons come last on Hasarlı: a form under a row opened, and sent, meanwhile stays.</summary>
    [Fact]
    public async Task A_form_under_a_damaged_row_stays_when_the_reasons_come()
    {
        await using var desk = new Desk();
        var reasons = new TaskCompletionSource();
        desk.Reasons = reasons.Task;
        var root = await desk.BeginAsync<DamagedPage>();
        await desk.ChooseLocationAsync(Shop);
        await desk.Screen.ClickAsync("Fire yaz"); // of the row: opens the form
        await desk.Screen.ClickAsync("Fire yaz", first: false);
        Assert.Single(desk.Sent);

        reasons.SetResult();
        await root.QuiescenceTask;
        await desk.Screen.ClickAsync("Fire yaz", first: false);
        SentTheSame(desk);
    }

    /// <summary>
    /// The press comes in the same movement of the hand as the shelf: it waits for the lookup and goes on by itself, with the rows of the
    /// shelf still on their way. The form is not drawn in between, and yet it may not take the only row.
    /// </summary>
    [Theory]
    [InlineData(typeof(StockMovePage), "Kaynak raf", "Taşı")]
    [InlineData(typeof(ConditionChangePage), "Raf", "Durumu değiştir")]
    public async Task Goods_sent_while_the_shelf_was_looked_up_are_sent_again_as_they_were(Type page, string box, string save)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(page);
        await desk.ChooseProductAsync(Tracked);
        var (lookup, rows, answer) = (new TaskCompletionSource(), new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Lookup, desk.Rows, desk.Written) = (lookup.Task, rows.Task, answer.Task);
        var reading = desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("AA01"));
        var press = desk.Screen.ClickAsync(save);
        lookup.SetResult();
        await desk.UntilAsync(() => desk.Sent.Count == 1);
        rows.SetResult();
        await reading;
        answer.SetResult();
        await press;
        await desk.Screen.ClickAsync(save);

        SentTheSame(desk);
        Assert.Null(desk.Sent[0].Lines[0].FromBatchId);

        // The user's own tap is another matter: these are other goods.
        await desk.Screen.TapAsync("6205");
        await desk.Screen.ClickAsync(save);
        Assert.NotNull(desk.Sent[2].Lines[0].FromBatchId);
        Assert.NotEqual(desk.Sent[0].IdempotencyKey, desk.Sent[2].IdempotencyKey);
    }

    /// <summary>Lost once, another shelf chosen and sent before its rows came, and lost again.</summary>
    [Theory]
    [InlineData(typeof(StockMovePage), "Kaynak raf", "Taşı")]
    [InlineData(typeof(ConditionChangePage), "Raf", "Durumu değiştir")]
    public async Task Another_shelf_sent_after_a_lost_answer_is_sent_again_as_it_was(Type page, string box, string save)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(page);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("AA01"));
        await desk.Screen.ClickAsync(save);
        var rows = new TaskCompletionSource();
        desk.Rows = rows.Task;
        var reading = desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("AA02"));
        await desk.UntilAsync(() => desk.Picker(box).Value?.Id == OtherDepotShelf.Id);
        await desk.Screen.ClickAsync(save);
        rows.SetResult();
        await reading;
        await desk.Screen.ClickAsync(save);

        Assert.NotEqual(desk.Sent[0].IdempotencyKey, desk.Sent[1].IdempotencyKey);
        desk.Sent.RemoveAt(0);
        SentTheSame(desk);
        Assert.Null(desk.Sent[0].Lines[0].FromBatchId);
    }

    /// <summary>The shelves of a chosen location come after the form was sent for it: what the page then does for the change is too late.</summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), "Raf", "Kaydet")]
    [InlineData(typeof(StockExitPage), "Kaynak raf", "Kaydet")]
    [InlineData(typeof(StockMovePage), "Kaynak raf", "Taşı")]
    [InlineData(typeof(ConditionChangePage), "Raf", "Durumu değiştir")]
    [InlineData(typeof(DamagedPage), "Kaynak raf", "Hasarlıya al")]
    public async Task A_form_sent_before_the_shelves_of_its_new_location_came_is_sent_again_as_it_was(Type page, string box, string save)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(page);
        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        if (page == typeof(StockExitPage))
        {
            await desk.Screen.ClickAsync("Raf seç");
        }

        await desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("B:MGZ:AA01"));
        Assert.Equal(ShopShelf.Id, desk.Picker(box).Value?.Id);
        await desk.Screen.ClickAsync(save);
        shelves.SetResult();
        await moving;
        await desk.Screen.ClickAsync(save);

        SentTheSame(desk);
        Assert.Equal(Shop, desk.Sent[0].BranchId);

        // Another location chosen by the user is a change of the form as ever.
        await desk.ChooseLocationAsync(Depot);
        Assert.All(desk.Screen.Parts<BinPicker>(), p => Assert.Null(p.Value));
    }

    /// <summary>Written before the shelves of its new location came: the word that it was written stays, or the user would enter it again.</summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), "Raf", "Kaydet")]
    [InlineData(typeof(StockExitPage), "Kaynak raf", "Kaydet")]
    [InlineData(typeof(StockMovePage), "Kaynak raf", "Taşı")]
    [InlineData(typeof(ConditionChangePage), "Raf", "Durumu değiştir")]
    [InlineData(typeof(DamagedPage), "Kaynak raf", "Hasarlıya al")]
    public async Task What_was_written_before_the_shelves_of_its_new_location_came_stays_said(Type page, string box, string save)
    {
        await using var desk = new Desk { Succeeds = true };
        await desk.OpenAsync(page);
        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        if (page != typeof(StockExitPage))
        {
            await desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("B:MGZ:AA01"));
        }

        await desk.Screen.ClickAsync(save);
        shelves.SetResult();
        await moving;
        Assert.Single(desk.Screen.Parts<OperationResultPanel>());

        if (page == typeof(StockMovePage) || page == typeof(ConditionChangePage) || page == typeof(DamagedPage))
        {
            await desk.ChooseLocationAsync(Depot);
            Assert.Empty(desk.Screen.Parts<OperationResultPanel>()); // a form for the next location, as ever
        }
    }

    /// <summary>What was typed for a new location before its shelves came is not taken away when they come.</summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), "Raf")]
    [InlineData(typeof(StockExitPage), "Kaynak raf")]
    [InlineData(typeof(StockMovePage), "Kaynak raf")]
    [InlineData(typeof(ConditionChangePage), "Raf")]
    [InlineData(typeof(DamagedPage), "Kaynak raf")]
    public async Task What_was_typed_before_the_shelves_of_its_new_location_came_stays(Type page, string box)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(page);
        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        if (page == typeof(StockExitPage))
        {
            await desk.Screen.ClickAsync("Raf seç");
        }

        await desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("B:MGZ:AA01"));
        shelves.SetResult();
        await moving;

        Assert.Equal(
            (Tracked.ProductId, 3m, ShopShelf.Id),
            (desk.Screen.Parts<ProductPicker>()[0].Value?.ProductId, desk.Screen.Parts<QuantityField>()[0].Quantity, desk.Picker(box).Value?.Id));
    }

    /// <summary>Raf Taşı and Muhafaza Değiştir: the card of a row of the location before comes after the choice and is not for the new form.</summary>
    [Theory]
    [InlineData(typeof(StockMovePage), "Kaynak raf")]
    [InlineData(typeof(ConditionChangePage), "Raf")]
    public async Task The_card_of_a_row_of_the_location_before_does_not_fill_the_new_form(Type page, string box)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(page);
        var card = new TaskCompletionSource();
        desk.Card = card.Task;
        var tapped = desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("AA01")); // its only row comes chosen
        await desk.UntilAsync(() => desk.CardsAsked == 1);
        await desk.ChooseLocationAsync(Shop);
        card.SetResult();
        await tapped;

        Assert.Null(desk.Screen.Parts<ProductPicker>()[0].Value);
    }

    /// <summary>Goods marked at a new location before its shelves came: the rows of the location before do not come back with the answer.</summary>
    [Fact]
    public async Task A_mark_before_the_shelves_came_does_not_bring_back_the_rows_of_the_location_before()
    {
        await using var desk = new Desk { Succeeds = true };
        await desk.OpenAsync(typeof(DamagedPage));
        Assert.Single(desk.Screen.Buttons("Fire yaz"));
        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        await desk.Screen.ClickAsync("Hasarlıya al");
        Assert.Equal(Shop, Assert.Single(desk.Sent).BranchId);
        Assert.Empty(desk.Screen.Buttons("Fire yaz"));

        shelves.SetResult();
        await moving;
        Assert.Single(desk.Screen.Buttons("Fire yaz"));
    }

    /// <summary>Hızlı İşlem: a shelf of the new location scanned before its shelves came is not taken out of the form again.</summary>
    [Fact]
    public async Task A_shelf_scanned_before_the_shelves_of_its_new_location_came_stays()
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(QuickOperationPage));
        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        await ScanAsync(desk, "B:MGZ:AA01");
        shelves.SetResult();
        await moving;
        Assert.Equal((Shop, "AA01"), (desk.Location, desk.Scanned));
        Assert.Contains("1 kalem", await desk.HtmlAsync(), StringComparison.Ordinal);

        await desk.ChooseLocationAsync(Depot);
        Assert.Equal((Depot, string.Empty), (desk.Location, desk.Scanned));
    }

    /// <summary>
    /// Hızlı İşlem: what was done since the choice is not taken away by the shelves of the new location: a code that was refused, one only typed so
    /// far, a shelf still looked up.
    /// </summary>
    [Theory]
    [InlineData("refused")]
    [InlineData("typed")]
    [InlineData("looked up")]
    public async Task What_was_done_at_the_shelf_box_since_the_choice_stays_when_the_shelves_come(string what)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(QuickOperationPage));
        var (shelves, lookup) = (new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        desk.Lookup = what == "looked up" ? lookup.Task : Task.CompletedTask;
        var done = what switch
        {
            "refused" => ScanAsync(desk, "ZZ99"),
            "typed" => desk.Screen.TypeAsync(ShelfBox, "AA0"),
            _ => ScanAsync(desk, "AA01"),
        };
        shelves.SetResult();
        await moving;
        lookup.SetResult();
        await done;

        Assert.Equal(
            what switch { "refused" => ("ZZ99", "Raf bulunamadı.", false), "typed" => ("AA0", null, false), _ => ("AA01", (string?)null, true) },
            (desk.Scanned, desk.ScanError, (await desk.HtmlAsync()).Contains("MGZ · AA01", StringComparison.Ordinal)));
        Assert.Empty(desk.Screen.Parts<MudProgressLinear>());
    }

    /// <summary>Stok Çıkış drops the shelves of the location before at once: one chosen while it asks for the lines in turn stays, sent or not.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_shelf_chosen_while_an_exit_asks_for_its_lines_stays(bool sent)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(StockExitPage));
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        await desk.Screen.ClickAsync("Satır ekle");
        await desk.Screen.RunAsync(() => desk.Screen.Parts<ProductPicker>()[1].ValueChanged.InvokeAsync(Tracked));
        await desk.Screen.TypeAsync("Miktar", "2", 1);
        await desk.Screen.ClickAsync("Raf seç", first: false);
        await desk.Screen.RunAsync(() => desk.Picker("Kaynak raf").ResolveAsync("AA01"));
        var answer = new TaskCompletionSource();
        desk.PerLine = answer.Task;
        var moving = desk.ChooseLocationAsync(Shop);
        await desk.UntilAsync(() => desk.Waiting == 1);
        Assert.Null(desk.Picker("Kaynak raf").Value);
        await desk.Screen.RunAsync(() => desk.Picker("Kaynak raf").ResolveAsync("AA01"));
        if (sent)
        {
            await desk.Screen.ClickAsync("Kaydet");
        }

        answer.SetResult();
        await moving;
        Assert.Equal(ShopShelf.Id, desk.Picker("Kaynak raf").Value?.Id);
        if (sent)
        {
            await desk.Screen.ClickAsync("Kaydet");
            SentTheSame(desk);
        }
    }

    /// <summary>
    /// A shelf the user named is dropped for its location: the box says so, and nothing is taken from a suggested shelf until the user has
    /// named another or emptied the box.
    /// </summary>
    [Theory]
    [InlineData(typeof(DamagedPage), "Hasarlıya al", false)]
    [InlineData(typeof(StockExitPage), "Kaydet", false)]
    [InlineData(typeof(DamagedPage), "Hasarlıya al", true)]
    [InlineData(typeof(StockExitPage), "Kaydet", true)]
    public async Task A_dropped_shelf_is_said_and_not_replaced_by_a_suggested_one(Type page, string save, bool byHand)
    {
        await using var desk = new Desk { LocationsFail = true, DeviceIsAt = byHand ? null : Depot };
        await desk.OpenAsync(page);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        if (page == typeof(StockExitPage))
        {
            await desk.Screen.ClickAsync("Raf seç");
        }

        await desk.Screen.RunAsync(() => desk.Picker("Kaynak raf").ResolveAsync("B:MGZ:AA01"));
        desk.LocationsFail = false;
        await desk.Screen.ClickAsync(Again);
        if (byHand)
        {
            await desk.ChooseLocationAsync(Depot);
        }

        Assert.Contains(BinInput.OtherLocation, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(save);
        Assert.Empty(desk.Sent);

        await desk.Screen.TypeAsync("Kaynak raf", string.Empty);
        Assert.DoesNotContain(BinInput.OtherLocation, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(save);
        Assert.Equal((Depot, null), (Assert.Single(desk.Sent).BranchId, desk.Sent[0].Lines[0].FromBinId));
    }

    /// <summary>The same when an exit goes from one location to another: its lines stay.</summary>
    [Fact]
    public async Task An_exit_that_moves_says_which_shelf_it_dropped()
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(StockExitPage));
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        await desk.Screen.ClickAsync("Raf seç");
        await desk.Screen.RunAsync(() => desk.Picker("Kaynak raf").ResolveAsync("AA01"));
        await desk.ChooseLocationAsync(Shop);

        Assert.Contains(BinInput.OtherLocation, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync("Kaydet");
        Assert.Empty(desk.Sent);
        await desk.Screen.ClickAsync("Otomatik öneriye dön");
        await desk.Screen.ClickAsync("Kaydet");
        Assert.Equal((Shop, null), (Assert.Single(desk.Sent).BranchId, desk.Sent[0].Lines[0].FromBinId));
    }

    /// <summary>Goods marked before the shelves of the location came lie in Hasarlı, which nobody has read yet.</summary>
    [Fact]
    public async Task Hasarli_is_not_called_empty_after_a_mark_before_the_shelves_came()
    {
        await using var desk = new Desk { Succeeds = true };
        var shelves = new TaskCompletionSource();
        desk.Shelves = shelves.Task;
        var root = await desk.BeginAsync<DamagedPage>();
        await desk.ChooseProductAsync(Tracked);
        await desk.UntilAsync(() => !desk.Screen.Button("Hasarlıya al").Disabled);
        await desk.Screen.TypeAsync("Miktar", "3");
        await desk.Screen.ClickAsync("Hasarlıya al");
        Assert.Single(desk.Sent);
        Assert.DoesNotContain("alanı boş", await desk.HtmlAsync(), StringComparison.Ordinal);

        shelves.SetResult();
        await root.QuiescenceTask;
        Assert.DoesNotContain("alanı boş", await desk.HtmlAsync(), StringComparison.Ordinal);
        Assert.Single(desk.Screen.Buttons("Fire yaz"));
    }

    /// <summary>
    /// A save without an answer, another location chosen and the first one again before the shelves of the other came: the form stands there as it was
    /// sent, with the word that it may be written, and goes again under its key. At the other location nothing is said of it.
    /// </summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), "Raf")]
    [InlineData(typeof(StockExitPage), "Kaynak raf")]
    public async Task A_lost_save_is_still_said_back_at_its_location(Type page, string box)
    {
        await using var desk = new Desk();
        await desk.OpenAsync(page);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        if (page == typeof(StockExitPage))
        {
            await desk.Screen.ClickAsync("Raf seç");
        }

        await desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync("AA01"));
        await desk.Screen.ClickAsync("Kaydet");
        Assert.Contains(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);

        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        Assert.DoesNotContain(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.ChooseLocationAsync(Depot);
        shelves.SetResult();
        await moving;

        Assert.Contains(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync("Kaydet");
        SentTheSame(desk);
    }

    /// <summary>
    /// The forms that are emptied at the choice: one whose answer is missing waits under its location and stands there again, with its notice and its
    /// key, whatever was done at the other one. There nothing of it is shown or sent, and its goods do not stand in what is typed there.
    /// </summary>
    [Theory]
    [MemberData(nameof(WaitingForms))]
    public async Task A_lost_form_waits_at_its_location(Type page, string there)
    {
        var (box, save) = Emptied[page];
        await using var desk = new Desk();
        await desk.OpenAsync(page);
        await FillAsync(desk, box, "AA01", "3");
        await desk.Screen.ClickAsync(save);
        var lost = Assert.Single(desk.Sent);

        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        AssertEmpty(desk, box);
        Assert.DoesNotContain(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);
        if (there == "shelves came")
        {
            shelves.SetResult();
            await moving;
            AssertEmpty(desk, box);
        }

        if (there is "typed" or "saved" or "lost")
        {
            await FillAsync(desk, box, "AA01", "5");
        }

        if (there is "saved" or "lost")
        {
            desk.Succeeds = there == "saved";
            await desk.Screen.ClickAsync(save);
            desk.Succeeds = false;
            Assert.Equal((Shop, ShopShelf.Id), (desk.Sent[1].BranchId, desk.Sent[1].Lines[0].FromBinId!.Value));
        }

        await desk.ChooseLocationAsync(Depot);
        shelves.TrySetResult();
        await moving;
        Assert.Contains(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(save);
        Assert.Equal(IdempotencyKeyHolder.Fingerprint(lost), IdempotencyKeyHolder.Fingerprint(desk.Sent[^1]));

        if (there == "lost")
        {
            // Each location has its own.
            await desk.ChooseLocationAsync(Shop);
            await desk.Screen.ClickAsync(save);
            Assert.Equal(IdempotencyKeyHolder.Fingerprint(desk.Sent[1]), IdempotencyKeyHolder.Fingerprint(desk.Sent[^1]));
        }
    }

    /// <summary>A form that was refused, or changed since its answer was lost, is not in doubt as it stands: it goes with its location.</summary>
    [Theory]
    [MemberData(nameof(FormsNotInDoubt))]
    public async Task A_form_that_is_not_in_doubt_does_not_come_back(Type page, string why)
    {
        var (box, save) = Emptied[page];
        await using var desk = new Desk { Available = why == "refused" ? 1 : null };
        await desk.OpenAsync(page);
        await FillAsync(desk, box, "AA01", "3");
        await desk.Screen.ClickAsync(save);
        if (why == "changed")
        {
            await desk.Screen.TypeAsync("Not", "sabah");
        }

        await desk.ChooseLocationAsync(Shop);
        await desk.ChooseLocationAsync(Depot);
        AssertEmpty(desk, box);

        if (why == "changed")
        {
            // The very same goods entered again are that save again, not a second one.
            await FillAsync(desk, box, "AA01", "3");
            await desk.Screen.ClickAsync(save);
            SentTheSame(desk);
        }
    }

    /// <summary>A form waits with the tab it was sent from: under the other one it would be another operation.</summary>
    [Fact]
    public async Task A_lost_move_comes_back_under_its_tab()
    {
        await using var desk = new Desk(InventoryPermissions.StockMoveCorrect);
        await desk.OpenAsync(typeof(StockMovePage));
        await FillAsync(desk, "Kaynak raf", "AA01", "3");
        await desk.Screen.ClickAsync("Taşı");
        await desk.ChooseLocationAsync(Shop);
        await desk.Screen.RunAsync(() => desk.Screen.Parts<MudTabs>().Single().ActivePanelIndexChanged.InvokeAsync(1));
        Assert.Single(desk.Screen.Buttons("Düzelt"));
        await desk.ChooseLocationAsync(Depot);
        await desk.Screen.ClickAsync("Taşı");
        SentTheSame(desk);
    }

    private static async Task FillAsync(Desk desk, string box, string shelf, string quantity)
    {
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.RunAsync(() => desk.Picker(box).ResolveAsync(shelf));
        await desk.Screen.TypeAsync("Miktar", quantity);
    }

    private static void AssertEmpty(Desk desk, string box) => Assert.Equal(
        (null, null, null), (desk.Screen.Parts<ProductPicker>()[0].Value, desk.Screen.Parts<QuantityField>()[0].Quantity, desk.Picker(box).Value));

    /// <summary>The same of a form under a row of Hasarlı, also when the other location was there in full: opened anew it would have another key.</summary>
    [Theory]
    [InlineData("Fire yaz", false)]
    [InlineData("Fire yaz", true)]
    [InlineData("Rafa geri al", false)]
    [InlineData("Rafa geri al", true)]
    public async Task A_lost_form_under_a_damaged_row_waits_at_its_location(string action, bool shelvesCame)
    {
        await using var desk = new Desk(InventoryPermissions.DamagedRestore);
        await desk.OpenAsync(typeof(DamagedPage));
        await desk.Screen.ClickAsync(action);
        await desk.Screen.ClickAsync(action, first: false);
        Assert.Contains(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);

        var shelves = new TaskCompletionSource();
        (desk.Shelves, desk.SlowAt) = (shelves.Task, Shop);
        var moving = desk.ChooseLocationAsync(Shop);
        Assert.Empty(desk.Screen.Buttons(action));
        if (shelvesCame)
        {
            shelves.SetResult();
            await moving;
            Assert.Single(desk.Screen.Buttons(action)); // of the row: no form is open under it
            Assert.DoesNotContain(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);

            // One sent here, and lost too, does not take the place of the other.
            await desk.Screen.ClickAsync(action);
            await desk.Screen.ClickAsync(action, first: false);
            Assert.Equal(Shop, desk.Sent[1].BranchId);
            desk.Sent.RemoveAt(1);
        }

        await desk.ChooseLocationAsync(Depot);
        if (!shelvesCame)
        {
            shelves.SetResult();
            await moving;
        }

        Assert.Contains(Lost, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(action, first: false);
        SentTheSame(desk);
    }

    /// <summary>A form under a row that was never sent, or was refused, is not kept: it goes with its location.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_form_under_a_damaged_row_that_is_not_in_doubt_goes_with_its_location(bool refused)
    {
        await using var desk = new Desk { Available = 1 };
        await desk.OpenAsync(typeof(DamagedPage));
        await desk.Screen.ClickAsync("Fire yaz");
        if (refused)
        {
            await desk.Screen.ClickAsync("Fire yaz", first: false);
            Assert.Single(desk.Sent);
        }

        await desk.ChooseLocationAsync(Shop);
        await desk.ChooseLocationAsync(Depot);
        Assert.Single(desk.Screen.Buttons("Fire yaz"));
    }

    /// <summary>A form under a row, sent without an answer, stays while Hasarlı is read again for another reason: opened anew it had another key.</summary>
    [Fact]
    public async Task A_lost_form_under_a_damaged_row_stays_when_the_area_is_read_again()
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(DamagedPage));
        await desk.Screen.ClickAsync("Fire yaz");
        await desk.Screen.ClickAsync("Fire yaz", first: false);
        var lost = Assert.Single(desk.Sent);

        desk.Succeeds = true;
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "1");
        await desk.Screen.ClickAsync("Hasarlıya al");
        await desk.Screen.ClickAsync("Fire yaz", first: false);

        Assert.Equal(3, desk.Sent.Count);
        Assert.Equal(IdempotencyKeyHolder.Fingerprint(lost), IdempotencyKeyHolder.Fingerprint(desk.Sent[2]));
        Assert.Single(desk.Screen.Buttons("Fire yaz")); // written: the form is gone
    }

    /// <summary>The same button of the row does not open the sent form anew; the other one, and "Vazgeç", are the user's word.</summary>
    [Fact]
    public async Task A_lost_form_under_a_damaged_row_is_not_opened_anew()
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(DamagedPage));
        await desk.Screen.ClickAsync("Fire yaz");
        await desk.Screen.ClickAsync("Fire yaz", first: false);
        await desk.Screen.ClickAsync("Fire yaz");
        await desk.Screen.ClickAsync("Fire yaz", first: false);
        SentTheSame(desk);

        await desk.Screen.ClickAsync("Vazgeç");
        Assert.Single(desk.Screen.Buttons("Fire yaz"));
    }

    /// <summary>Two taps on a row: the slower card does not put a new form in the place of the one that was filled and sent meanwhile.</summary>
    [Fact]
    public async Task A_form_under_a_damaged_row_is_not_replaced_by_an_earlier_tap()
    {
        await using var desk = new Desk();
        await desk.OpenAsync(typeof(DamagedPage));
        var card = new TaskCompletionSource();
        desk.Card = card.Task;
        var slow = desk.Screen.ClickAsync("Fire yaz");
        desk.Card = Task.CompletedTask;
        await desk.Screen.ClickAsync("Fire yaz");
        await desk.Screen.ClickAsync("Fire yaz", first: false);
        card.SetResult();
        await slow;
        await desk.Screen.ClickAsync("Fire yaz", first: false);

        SentTheSame(desk);
    }

    /// <summary>What was typed while the locations were unread, with a shelf of the location that is there afterwards, stays.</summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), "Raf", "Fatura / irsaliye no ya da not")]
    [InlineData(typeof(StockMovePage), "Kaynak raf", "Not")]
    [InlineData(typeof(ConditionChangePage), "Raf", "Not")]
    [InlineData(typeof(DamagedPage), "Kaynak raf", "Not")]
    public async Task What_was_typed_before_the_locations_were_read_again_stays(Type page, string shelf, string note)
    {
        await using var desk = new Desk { LocationsFail = true };
        await TypeAsync(desk, page, shelf, note, "B:DEPO:AA01");

        Assert.Equal((Depot, Tracked, 3m, "üst kat", DepotShelf.Id), Typed(desk, shelf, note));
    }

    /// <summary>A shelf of another location cannot stay in the form of this one; the rest does.</summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), "Raf", "Fatura / irsaliye no ya da not")]
    [InlineData(typeof(StockMovePage), "Kaynak raf", "Not")]
    [InlineData(typeof(StockMovePage), "Hedef raf", "Not")]
    [InlineData(typeof(ConditionChangePage), "Raf", "Not")]
    [InlineData(typeof(DamagedPage), "Kaynak raf", "Not")]
    public async Task Only_a_shelf_of_another_location_goes(Type page, string shelf, string note)
    {
        await using var desk = new Desk { LocationsFail = true };
        await TypeAsync(desk, page, shelf, note, "B:MGZ:AA01");

        Assert.Equal((Depot, Tracked, 3m, "üst kat", null), Typed(desk, shelf, note));
    }

    /// <summary>Without a remembered location the first one is chosen by hand: that is no change of place either. The next one is.</summary>
    [Fact]
    public async Task The_first_location_chosen_leaves_the_form_and_another_one_clears_it()
    {
        await using var desk = new Desk { LocationsFail = true, DeviceIsAt = null };
        await TypeAsync(desk, typeof(StockMovePage), "Kaynak raf", "Not", "B:MGZ:AA01");
        Assert.Null(desk.Location);

        await desk.ChooseLocationAsync(Shop);
        Assert.Equal((Shop, Tracked, 3m, "üst kat", ShopShelf.Id), Typed(desk, "Kaynak raf", "Not"));

        await desk.ChooseLocationAsync(Depot);
        Assert.Equal((Depot, null, null, null, null), Typed(desk, "Kaynak raf", "Not"));
    }

    /// <summary>Stok Çıkış asks where the goods would come from once it knows the location.</summary>
    [Fact]
    public async Task An_exit_gets_its_suggestion_with_the_location()
    {
        await using var desk = new Desk { LocationsFail = true };
        await desk.OpenAsync(typeof(StockExitPage));
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        Assert.DoesNotContain("AB77", await desk.HtmlAsync(), StringComparison.Ordinal);

        desk.LocationsFail = false;
        await desk.Screen.ClickAsync(Again);
        Assert.Contains("AB77", await desk.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(3m, desk.Screen.Parts<QuantityField>()[0].Quantity);
    }

    /// <summary>Stok Çıkış asks something for each line in turn: a line added or deleted before the answer came does not stop it.</summary>
    [Theory]
    [InlineData("location", "Satır ekle", 3)]
    [InlineData("location", "Satırı sil", 1)]
    [InlineData("customer", "Satır ekle", 3)]
    [InlineData("customer", "Satırı sil", 1)]
    [InlineData("refusal", "Satır ekle", 3)]
    [InlineData("refusal", "Satırı sil", 1)]
    public async Task An_exit_goes_on_when_its_lines_change_meanwhile(string asks, string button, int lines)
    {
        await using var desk = new Desk(InventoryPermissions.PriceView) { Available = 1 };
        await desk.OpenAsync(typeof(StockExitPage));
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        await desk.Screen.ClickAsync("Satır ekle");
        await desk.Screen.RunAsync(() => desk.Screen.Parts<ProductPicker>()[1].ValueChanged.InvokeAsync(Tracked));
        await desk.Screen.TypeAsync("Miktar", "3", 1);

        var answer = new TaskCompletionSource();
        desk.PerLine = answer.Task;
        var asking = asks switch
        {
            "location" => desk.ChooseLocationAsync(Shop),
            "customer" => desk.Screen.RunAsync(() => desk.Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(
                new PartyListItem(Guid.NewGuid(), "C-1", "Çelik Makina", PartyKind.Company, true, false, true))),
            _ => desk.Screen.ClickAsync("Kaydet"),
        };
        await desk.UntilAsync(() => desk.Waiting == 1);
        await desk.Screen.ClickAsync(button);
        answer.SetResult();
        await asking;

        Assert.Equal(lines, desk.Screen.Parts<ProductPicker>().Count);
        Assert.Equal(2, desk.Waiting); // the second line was asked for too
    }

    /// <summary>A shelf scanned while the shelves, or the locations, are read again moves the form to its location; the answer does not take it back.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_shelf_scanned_while_reading_again_stays(bool shelves)
    {
        await using var desk = new Desk { ShelvesFail = shelves, LocationsFail = !shelves };
        await desk.OpenAsync(typeof(QuickOperationPage));
        var slow = new TaskCompletionSource();
        (desk.ShelvesFail, desk.LocationsFail) = (false, false);
        (desk.Shelves, desk.Device, desk.SlowAt) = (shelves ? slow.Task : Task.CompletedTask, shelves ? Task.CompletedTask : slow.Task, Depot);
        var again = desk.Screen.ClickAsync(Again);
        await ScanAsync(desk, "B:MGZ:AA01");
        Assert.Equal((Shop, "AA01"), (desk.Location, desk.Scanned));

        slow.SetResult();
        await again;
        Assert.Equal((Shop, "AA01"), (desk.Location, desk.Scanned));
        Assert.Contains("1 kalem", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>A shelf that could not be looked up without the locations is looked up once they are there.</summary>
    [Theory]
    [InlineData("B:MGZ:AA01")]
    [InlineData("AA01")]
    public async Task A_shelf_scanned_before_the_locations_were_read_is_found_afterwards(string scanned)
    {
        await using var desk = new Desk { LocationsFail = true };
        await desk.OpenAsync(typeof(QuickOperationPage));
        await ScanAsync(desk, scanned);
        desk.LocationsFail = false;
        await desk.Screen.ClickAsync(Again);

        Assert.Equal((scanned == "AA01" ? Depot : Shop, "AA01"), (desk.Location, desk.Scanned));
        var html = await desk.HtmlAsync();
        Assert.Contains("1 kalem", html, StringComparison.Ordinal);
        Assert.DoesNotContain("okunamadı", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// Hızlı İşlem without a location: a label is still looked up when the first one is chosen in the box. The choice stands; a shelf of that location
    /// is opened, one of another is refused in words.
    /// </summary>
    [Theory]
    [InlineData("B:DEPO:AA01", false)]
    [InlineData("B:DEPO:AA01", true)]
    [InlineData("B:MGZ:AA01", false)]
    [InlineData("B:MGZ:AA01", true)]
    public async Task The_first_location_chosen_stands_against_a_shelf_still_looked_up(string label, bool shelvesFirst)
    {
        await using var desk = new Desk { DeviceIsAt = null };
        await desk.OpenAsync(typeof(QuickOperationPage));
        var (lookup, shelves) = (new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Lookup, desk.Shelves) = (lookup.Task, shelves.Task);
        var scan = ScanAsync(desk, label);
        var choosing = desk.ChooseLocationAsync(Shop);
        foreach (var comes in shelvesFirst ? new[] { shelves, lookup } : [lookup, shelves])
        {
            comes.SetResult();
        }

        await Task.WhenAll(scan, choosing);
        await ScannedForTheShopAsync(desk, label);
    }

    /// <summary>The same for a scan that still waits for the locations: the box can be used before the device's own location is known.</summary>
    [Theory]
    [InlineData("B:DEPO:AA01")]
    [InlineData("B:MGZ:AA01")]
    [InlineData("AA01")]
    public async Task The_first_location_chosen_stands_against_a_scan_that_waits_for_the_locations(string scanned)
    {
        await using var desk = new Desk();
        var device = new TaskCompletionSource();
        desk.Device = device.Task;
        var root = await desk.BeginAsync<QuickOperationPage>();
        var scan = ScanAsync(desk, scanned);
        var choosing = desk.ChooseLocationAsync(Shop);
        device.SetResult();
        await Task.WhenAll(scan, choosing);
        await root.QuiescenceTask;
        await ScannedForTheShopAsync(desk, scanned);
    }

    /// <summary>What was refused for want of a location is read again for the first one chosen, at once; a label of another location does not move the form.</summary>
    [Theory]
    [InlineData("AA01")]
    [InlineData("B:DEPO:YOK")]
    public async Task A_shelf_refused_without_a_location_is_read_for_the_first_one_chosen(string scanned)
    {
        await using var desk = new Desk { DeviceIsAt = null };
        await desk.OpenAsync(typeof(QuickOperationPage));
        await ScanAsync(desk, scanned);
        Assert.NotNull(desk.ScanError);
        var shelves = new TaskCompletionSource();
        desk.Shelves = shelves.Task;
        var choosing = desk.ChooseLocationAsync(Shop);
        await ScannedForTheShopAsync(desk, scanned);

        // What is said and typed from then on stays when the shelves come, and when they are read again.
        await ScanAsync(desk, "ZZ99");
        await desk.Screen.TypeAsync(ShelfBox, "AA0");
        (desk.Lookup, desk.ShelvesFail) = (new TaskCompletionSource().Task, true);
        shelves.SetResult();
        await choosing.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal((Shop, "AA0", "Raf bulunamadı."), (desk.Location, desk.Scanned, desk.ScanError));
    }

    /// <summary>A label refused because another location had been chosen does not take the form there either when the shelves are read once more.</summary>
    [Fact]
    public async Task A_label_refused_for_the_location_chosen_does_not_move_the_form_later()
    {
        await using var desk = new Desk { DeviceIsAt = null, ShelvesFail = true };
        await desk.OpenAsync(typeof(QuickOperationPage));
        var lookup = new TaskCompletionSource();
        desk.Lookup = lookup.Task;
        var scan = ScanAsync(desk, "B:DEPO:AA01");
        await desk.ChooseLocationAsync(Shop);
        lookup.SetResult();
        await scan;
        desk.ShelvesFail = false;
        await desk.Screen.ClickAsync(Again);
        await ScannedForTheShopAsync(desk, "B:DEPO:AA01");
    }

    private static async Task ScannedForTheShopAsync(Desk desk, string scanned)
    {
        var depots = scanned.StartsWith("B:DEPO", StringComparison.Ordinal);
        Assert.Equal((Shop, depots ? scanned : "AA01", depots ? BinInput.OtherLocation : null), (desk.Location, desk.Scanned, desk.ScanError));
        Assert.Equal((!depots, false), ((await desk.HtmlAsync()).Contains("MGZ · AA01", StringComparison.Ordinal), desk.Screen.Parts<MudProgressLinear>().Any()));
    }

    /// <summary>Whether the user may work at the location of a shelf is not known before the locations came: the shelf waits for them.</summary>
    [Theory]
    [InlineData("B:MGZ:AA01", false)]
    [InlineData("AA01", false)]
    [InlineData("B:MGZ:AA01", true)]
    public async Task A_shelf_scanned_before_the_locations_came_waits_for_them(string scanned, bool fails)
    {
        await using var desk = new Desk { LocationsFail = fails };
        var locations = new TaskCompletionSource();
        desk.Locations = locations.Task;
        var root = await desk.BeginAsync<QuickOperationPage>();
        var scan = ScanAsync(desk, scanned);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Null(desk.ScanError);

        locations.SetResult();
        await scan;
        await root.QuiescenceTask;

        if (fails)
        {
            Assert.Equal("Lokasyonlar okunamadı: Bağlantı yok.", desk.ScanError);
            return;
        }

        Assert.Equal((scanned == "AA01" ? Depot : Shop, "AA01", null), (desk.Location, desk.Scanned, desk.ScanError));
        Assert.Contains("1 kalem", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>A shelf whose rows could not be read is not an empty one; one read and empty is.</summary>
    [Theory]
    [InlineData(typeof(StockMovePage), true)]
    [InlineData(typeof(StockMovePage), false)]
    [InlineData(typeof(QuickOperationPage), true)]
    [InlineData(typeof(QuickOperationPage), false)]
    [InlineData(typeof(BinQueryPage), true)]
    [InlineData(typeof(BinQueryPage), false)]
    public async Task A_shelf_that_could_not_be_read_is_not_called_empty(Type page, bool fails)
    {
        await using var desk = new Desk { RowsFail = fails, Empty = !fails };
        if (page == typeof(BinQueryPage))
        {
            desk.Screen.Service<NavigationManager>().NavigateTo("/raf-sorgula?etiket=B:DEPO:AA01");
        }

        await desk.OpenAsync(page);
        if (page == typeof(StockMovePage))
        {
            await desk.Screen.RunAsync(() => desk.Picker("Kaynak raf").ResolveAsync("AA01"));
        }
        else if (page == typeof(QuickOperationPage))
        {
            await ScanAsync(desk, "AA01");
        }

        var html = await desk.HtmlAsync();
        Assert.Equal((fails, !fails), (html.Contains("Bağlantı yok.", StringComparison.Ordinal), html.Contains("Bu rafta stok yok", StringComparison.Ordinal)));
        Assert.Equal(!fails && page != typeof(StockMovePage), html.Contains("0 kalem", StringComparison.Ordinal));
    }

    /// <summary>Fills the form while the locations are unread, and reads them again.</summary>
    private static async Task TypeAsync(Desk desk, Type page, string shelf, string note, string scanned)
    {
        await desk.OpenAsync(page);
        await desk.ChooseProductAsync(Tracked);
        await desk.Screen.TypeAsync("Miktar", "3");
        await desk.Screen.TypeAsync(note, "üst kat");
        await desk.Screen.RunAsync(() => desk.Picker(shelf).ResolveAsync(scanned));
        Assert.NotNull(desk.Picker(shelf).Value);
        desk.LocationsFail = false;
        await desk.Screen.ClickAsync(Again);
    }

    private static (Guid? Location, ProductStockForm? Product, decimal? Quantity, string? Note, Guid? Shelf) Typed(Desk desk, string shelf, string note) => (
        desk.Location, desk.Screen.Parts<ProductPicker>()[0].Value, desk.Screen.Parts<QuantityField>()[0].Quantity,
        desk.Screen.Parts<MudTextField<string>>().Single(b => b.Label == note).GetState(b => b.Value), desk.Picker(shelf).Value?.Id);

    private static async Task ScanAsync(Desk desk, string label)
    {
        await desk.Screen.TypeAsync(ShelfBox, label);
        await desk.Screen.RunAsync(() => desk.Screen.Parts<MudTextField<string>>().Single(b => b.Label == ShelfBox).OnAdornmentClick.InvokeAsync(new()));
    }

    private static void SentTheSame(Desk desk)
    {
        Assert.Equal(2, desk.Sent.Count);
        Assert.Equal(IdempotencyKeyHolder.Fingerprint(desk.Sent[0]), IdempotencyKeyHolder.Fingerprint(desk.Sent[1]));
    }

    /// <summary>Two locations, the depot being the device's; a post is kept and its answer lost. Whatever is given a task answers once it is done.</summary>
    private sealed class Desk : IAsyncDisposable
    {
        private HtmlRootComponent root;

        public Desk(params string[] more)
        {
            Conditions.SetResult();
            Screen = ComponentRenderer.CreateFor(
                [
                    InventoryPermissions.StockEntryCreate, InventoryPermissions.StockMoveMove, InventoryPermissions.StockConditionChange, InventoryPermissions.DamagedMark,
                    InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitSell, InventoryPermissions.StockView, InventoryPermissions.BinsView,
                    .. more,
                ],
                services =>
                {
                    services.AddSingleton<NavigationManager>(new TransferScreenTests.Navigation());
                    services.AddSupplyValueFromQueryProvider();
                    services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
                    services.AddSingleton(Fake.Of<IInventoryClient>(InventoryAsync));
                    services.AddSingleton(Fake.Of<IStockOperationsClient>(OperationAsync));
                    services.AddSingleton(Fake.Of<IStockClient>(StockAsync));
                    services.AddSingleton(Fake.Of<IOrdersClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => Task.FromResult<object>(Of<IReadOnlyList<UnitSummary>>([]))));
                    services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<ISearchClient>(async (name, _) =>
                    {
                        await (name == nameof(ISearchClient.GetCurrentDeviceAsync) ? Device : throw new NotSupportedException(name));
                        return ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgah", Channels.Computer, DeviceIsAt));
                    }));
                });
        }

        public ComponentRenderer Screen { get; }

        public List<StockOperationRequest> Sent { get; } = [];

        public TaskCompletionSource Conditions { get; set; } = new();

        public Task Locations { get; set; } = Task.CompletedTask;

        public Task Shelves { get; set; } = Task.CompletedTask;

        /// <summary>The location whose shelves <see cref="Shelves"/> holds back; null for every one.</summary>
        public Guid? SlowAt { get; set; }

        public Task Device { get; set; } = Task.CompletedTask;

        public Guid? DeviceIsAt { get; init; } = Depot;

        /// <summary>The lookup of one shelf.</summary>
        public Task Lookup { get; set; } = Task.CompletedTask;

        public Task Rows { get; set; } = Task.CompletedTask;

        /// <summary>The card of a tapped row.</summary>
        public Task Card { get; set; } = Task.CompletedTask;

        /// <summary>How often a card was asked for.</summary>
        public int CardsAsked { get; private set; }

        /// <summary>A post is written and answered.</summary>
        public bool Succeeds { get; set; }

        public Task Reasons { get; set; } = Task.CompletedTask;

        public Task Written { get; set; } = Task.CompletedTask;

        /// <summary>What Stok Çıkış asks for each line (suggestion, last price).</summary>
        public Task PerLine { get; set; } = Task.CompletedTask;

        /// <summary>How often a line was asked for since <see cref="PerLine"/> was held back.</summary>
        public int Waiting { get; private set; }

        /// <summary>A post is refused for this much stock, instead of its answer being lost.</summary>
        public decimal? Available { get; init; }

        public bool LocationsFail { get; set; }

        public bool ShelvesFail { get; set; }

        public bool RowsFail { get; init; }

        public bool Empty { get; init; }

        /// <summary>The text of the shelf box of Hızlı İşlem.</summary>
        public string? Scanned => Screen.Parts<MudTextField<string>>().Single(b => b.Label == ShelfBox).GetState(b => b.Value);

        /// <summary>What stands under that box.</summary>
        public string? ScanError => Screen.Parts<MudTextField<string>>().Single(b => b.Label == ShelfBox).GetState(b => b.ErrorText);

        public Guid? Location => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").GetState(s => s.Value);

        public async Task OpenAsync(Type page) =>
            root = await (Task<HtmlRootComponent>)typeof(ComponentRenderer).GetMethod(nameof(ComponentRenderer.ShowAsync))!.MakeGenericMethod(page)
                .Invoke(Screen, [new Dictionary<string, object?>()])!;

        public async Task<HtmlRootComponent> BeginAsync<T>() where T : IComponent => root = await Screen.BeginAsync<T>();

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task ChooseLocationAsync(Guid location) =>
            Screen.RunAsync(() => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(location));

        public Task ChooseProductAsync(ProductStockForm product) => Screen.RunAsync(() => Screen.Parts<ProductPicker>()[0].ValueChanged.InvokeAsync(product));

        public BinPicker Picker(string label) => Screen.Parts<BinPicker>().Single(p => p.Label == label);

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 500 && !done(); i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
        }

        private async Task<object> InventoryAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IInventoryClient.GetBinBranchesAsync):
                    await Locations;
                    return LocationsFail ? Unread<IReadOnlyList<BinBranchSummary>>()
                        : Of<IReadOnlyList<BinBranchSummary>>([new(Depot, "DEPO", "Depo", true, 2, 2), new(Shop, "MGZ", "Mağaza", true, 1, 1)]);
                case nameof(IInventoryClient.GetStorageConditionsAsync):
                    await Conditions.Task;
                    return Of<IReadOnlyList<StorageConditionInfo>>([Boxed, Open]);
                case nameof(IInventoryClient.GetBinsAsync):
                    await (SlowAt is { } slow && slow != (Guid)args[0]! ? Task.CompletedTask : Shelves);
                    return ShelvesFail ? Unread<IReadOnlyList<BinInfo>>()
                        : Of<IReadOnlyList<BinInfo>>((Guid)args[0]! == Depot ? [DepotShelf, OtherDepotShelf, DepotDamaged] : [ShopShelf, ShopDamaged]);
                case nameof(IInventoryClient.ResolveBinAsync):
                    await Lookup;
                    return new[] { DepotShelf, OtherDepotShelf, ShopShelf }.FirstOrDefault(b => BinLabel.Format(b.BranchCode, b.Code) == (string)args[0]!) is { } found
                        ? Of(found) : ApiResult<BinInfo>.Failed(["Raf bulunamadı."]);
                default:
                    throw new NotSupportedException(name);
            }
        }

        private async Task<object> OperationAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IStockOperationsClient.GetFormAsync):
                    CardsAsked++;
                    await Card;
                    return Of(Tracked);
                case nameof(IStockOperationsClient.GetReasonsAsync):
                    await Reasons;
                    return Of<IReadOnlyList<StockReasonInfo>>([]);
                case nameof(IStockOperationsClient.GetLastSalePriceAsync):
                    await AskedAsync();
                    return Of(new LastSalePriceResult(null));
                case nameof(IStockOperationsClient.SuggestAsync):
                    await AskedAsync();
                    return Of<IReadOnlyList<PickSuggestionInfo>>([new(Guid.NewGuid(), "AB77", (Guid)args[2]!, Guid.NewGuid(), Open.Id, new DateOnly(2026, 1, 1), 3, 5)]);
                case nameof(IStockOperationsClient.PostAsync):
                    Sent.Add((StockOperationRequest)args[1]!);
                    await Written;
                    return Succeeds ? Of(new StockOperationResult(Guid.NewGuid(), false, []))
                        : Available is { } left ? new ApiResult<StockOperationResult> { Errors = ["Yeterli stok yok."], Available = left }
                        : new ApiResult<StockOperationResult> { Errors = [Lost], NoAnswer = true };
                default:
                    throw new NotSupportedException(name);
            }
        }

        private Task AskedAsync()
        {
            Waiting += PerLine == Task.CompletedTask ? 0 : 1;
            return PerLine;
        }

        private async Task<object> StockAsync(string name, object?[] args)
        {
            if (name == nameof(IStockClient.GetProductStockAsync))
            {
                return Of(new ProductStockDetail(Tracked.ProductId, new ProductStockLevels(Tracked.ProductId, []), []));
            }

            if (name != nameof(IStockClient.GetBinContentsAsync))
            {
                throw new NotSupportedException(name);
            }

            await Rows;
            return RowsFail ? Unread<BinContents>() : Empty ? Of(new BinContents(DepotShelf, 0, [])) : Of(new BinContents(DepotShelf, 1,
                [new BinContentRow(Tracked.ProductId, "RLM-1", "6205", Tracked.BaseUnitId, Batch, new DateOnly(2026, 1, 1), Open.Id, 5, DocumentRef.None)]));
        }

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        private static ApiResult<T> Unread<T>() => ApiResult<T>.Failed(["Bağlantı yok."]);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
