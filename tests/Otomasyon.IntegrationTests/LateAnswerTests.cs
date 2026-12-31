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

    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly StorageConditionInfo Boxed = new(Guid.NewGuid(), "Kutulu", 1, true, false, true);
    private static readonly StorageConditionInfo Open = new(Guid.NewGuid(), "Açık", 2, false, false, true);
    private static readonly BinInfo DepotShelf = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo OtherDepotShelf = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA02", null, true, true);
    private static readonly BinInfo ShopShelf = new(Guid.NewGuid(), Shop, "MGZ", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo DepotDamaged = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
    private static readonly BinInfo ShopDamaged = new(Guid.NewGuid(), Shop, "MGZ", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
    private static readonly ProductStockForm Tracked = new(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false);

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

        public Task Rows { get; set; } = Task.CompletedTask;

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
                    return Available is { } left ? new ApiResult<StockOperationResult> { Errors = ["Yeterli stok yok."], Available = left }
                        : new ApiResult<StockOperationResult> { Errors = ["Sunucu yanıt vermedi."], NoAnswer = true };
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
                [new BinContentRow(Tracked.ProductId, "RLM-1", "6205", Tracked.BaseUnitId, Guid.NewGuid(), new DateOnly(2026, 1, 1), Open.Id, 5, DocumentRef.None)]));
        }

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        private static ApiResult<T> Unread<T>() => ApiResult<T>.Failed(["Bağlantı yok."]);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
