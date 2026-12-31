using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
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

    private static void SentTheSame(Desk desk)
    {
        Assert.Equal(2, desk.Sent.Count);
        Assert.Equal(IdempotencyKeyHolder.Fingerprint(desk.Sent[0]), IdempotencyKeyHolder.Fingerprint(desk.Sent[1]));
    }

    /// <summary>Two locations, the depot being the device's; a post is kept and its answer lost. Whatever is given a task answers once it is done.</summary>
    private sealed class Desk : IAsyncDisposable
    {
        private HtmlRootComponent root;

        public Desk()
        {
            Conditions.SetResult();
            Screen = ComponentRenderer.CreateFor(
                [
                    InventoryPermissions.StockEntryCreate, InventoryPermissions.StockMoveMove, InventoryPermissions.StockConditionChange, InventoryPermissions.DamagedMark,
                    InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitSell, InventoryPermissions.StockView,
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
                    services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<ISearchClient>(async (name, _) =>
                    {
                        await (name == nameof(ISearchClient.GetCurrentDeviceAsync) ? Device : throw new NotSupportedException(name));
                        return ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgah", Channels.Computer, Depot));
                    }));
                });
        }

        public ComponentRenderer Screen { get; }

        public List<StockOperationRequest> Sent { get; } = [];

        public TaskCompletionSource Conditions { get; set; } = new();

        public Task Locations { get; set; } = Task.CompletedTask;

        public Task Shelves { get; set; } = Task.CompletedTask;

        public Task Device { get; set; } = Task.CompletedTask;

        public Task Rows { get; set; } = Task.CompletedTask;

        public Task Reasons { get; set; } = Task.CompletedTask;

        public Task Written { get; set; } = Task.CompletedTask;

        public bool LocationsFail { get; set; }

        public bool ShelvesFail { get; set; }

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
                    await Shelves;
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
                case nameof(IStockOperationsClient.PostAsync):
                    Sent.Add((StockOperationRequest)args[1]!);
                    await Written;
                    return new ApiResult<StockOperationResult> { Errors = ["Sunucu yanıt vermedi."], NoAnswer = true };
                default:
                    throw new NotSupportedException(name);
            }
        }

        private async Task<object> StockAsync(string name, object?[] args)
        {
            if (name != nameof(IStockClient.GetBinContentsAsync))
            {
                throw new NotSupportedException(name);
            }

            await Rows;
            return Of(new BinContents(DepotShelf, 1,
                [new BinContentRow(Tracked.ProductId, "RLM-1", "6205", Tracked.BaseUnitId, Guid.NewGuid(), new DateOnly(2026, 1, 1), Open.Id, 5, DocumentRef.None)]));
        }

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        private static ApiResult<T> Unread<T>() => ApiResult<T>.Failed(["Bağlantı yok."]);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
