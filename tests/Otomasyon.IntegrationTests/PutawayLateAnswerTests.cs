using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Putaway;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The two putaway forms and an answer that comes late, as in <see cref="LateAnswerTests"/>: it neither changes a form that was sent nor
/// brings the goods of another location (SOLID-11 web review 2).
/// </summary>
public sealed class PutawayLateAnswerTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Condition = Guid.NewGuid();
    private static readonly Guid List = Guid.NewGuid();
    private static readonly BinInfo Suggested = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo Scanned = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA02", null, true, true);
    private static readonly ProductStockForm Product = new(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false);

    /// <summary>"kullan" was tapped, then another shelf was scanned and the goods sent there: the tap's answer does not change the shelf any more.</summary>
    [Fact]
    public async Task A_suggested_shelf_does_not_replace_the_one_scanned_after_it()
    {
        await using var room = new Room();
        await room.ShowAsync<PutawayDetailPage>(new() { [nameof(PutawayDetailPage.Id)] = List });
        await room.Screen.RunAsync(() => room.Screen.Parts<ProductPicker>()[0].ValueChanged.InvokeAsync(Product));
        var slow = new TaskCompletionSource();
        room.Lookup = slow.Task;
        var tapped = room.Screen.RunAsync(() => room.Screen.Parts<MudButton>().Single(b => b.Class == "mb-2" && !b.Disabled && b.Variant == Variant.Text && b.Size == Size.Small)
            .OnClick.InvokeAsync(new()));
        room.Lookup = Task.CompletedTask;
        await room.Screen.RunAsync(() => room.Screen.Parts<BinPicker>().Single().ResolveAsync("AA02"));
        await room.Screen.ClickAsync("Rafla");
        slow.SetResult();
        await tapped;
        await room.Screen.ClickAsync("Rafla");

        Assert.Equal(2, room.Sent.Count);
        Assert.Equal(room.Sent[0], room.Sent[1]);
        Assert.Equal(Scanned.Id, ((ShelveRequest)room.Sent[1]).ToBinId);
    }

    /// <summary>Alone, the tap gives the suggested shelf; one that is no longer there is said in the box.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_suggested_shelf_is_read_like_a_typed_one(bool there)
    {
        await using var room = new Room { SuggestedIsThere = there };
        await room.ShowAsync<PutawayDetailPage>(new() { [nameof(PutawayDetailPage.Id)] = List });
        await room.Screen.RunAsync(() => room.Screen.Parts<ProductPicker>()[0].ValueChanged.InvokeAsync(Product));
        await room.Screen.RunAsync(() => room.Screen.Parts<MudButton>().Single(b => b.Class == "mb-2" && b.Size == Size.Small).OnClick.InvokeAsync(new()));

        Assert.Equal(there ? Suggested : null, room.Screen.Parts<BinPicker>().Single().Value);
        Assert.Equal(!there, room.Screen.Parts<MudTextField<string>>().Any(b => b.GetState(x => x.ErrorText) == "Raf bulunamadı."));
    }

    /// <summary>The goods of the location before come last: a list for this one is not opened with them.</summary>
    [Fact]
    public async Task Another_locations_goods_that_come_late_are_dropped()
    {
        await using var room = new Room();
        var slow = new TaskCompletionSource();
        room.SlowGoods = slow.Task;
        var root = await room.Screen.BeginAsync<NewPutawayPage>();
        await room.UntilAsync(() => room.GoodsAsked.Count == 1);
        await room.Screen.RunAsync(() => room.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Shop));
        await room.Screen.ClickAsync("Listeyi aç");
        slow.SetResult();
        await root.QuiescenceTask;
        await room.Screen.ClickAsync("Listeyi aç");

        var (first, second) = ((OpenPutawayRequest)room.Sent[0], (OpenPutawayRequest)room.Sent[1]);
        Assert.Equal((Shop, 2m), (first.BranchId, first.Lines!.Single().Quantity));
        Assert.Equal((first.IdempotencyKey, 2m), (second.IdempotencyKey, second.Lines!.Single().Quantity));
    }

    /// <summary>The goods of the location before are on the screen until another one is chosen, not until its goods are there: no list of this one is opened with them.</summary>
    [Fact]
    public async Task The_goods_of_the_location_before_cannot_be_sent_as_those_of_the_one_chosen()
    {
        await using var room = new Room();
        await room.ShowAsync<NewPutawayPage>([]);
        await room.ChooseLocationAsync(Shop);
        Assert.Single(room.Screen.Buttons("Listeyi aç"));
        var slow = new TaskCompletionSource();
        room.SlowGoods = slow.Task;
        var choosing = room.ChooseLocationAsync(Depot);
        foreach (var left in room.Screen.Buttons("Listeyi aç"))
        {
            await room.Screen.RunAsync(() => left.OnClick.InvokeAsync(new()));
        }

        Assert.Empty(room.Sent);
        slow.SetResult();
        await choosing;
        await room.Screen.ClickAsync("Listeyi aç");
        var opened = Assert.IsType<OpenPutawayRequest>(Assert.Single(room.Sent));
        Assert.Equal((Depot, 9m), (opened.BranchId, opened.Lines!.Single().Quantity));
    }

    /// <summary>The browser never says whether it kept the choice: the goods of the chosen location are read all the same, and a list is opened with them.</summary>
    [Fact]
    public async Task The_goods_of_a_chosen_location_are_read_before_the_browser_kept_the_choice()
    {
        await using var room = new Room();
        await room.ShowAsync<NewPutawayPage>([]);
        room.Store.Writing = new TaskCompletionSource().Task;
        _ = room.Screen.RunAsync(() => room.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Shop));
        await room.UntilAsync(() => room.GoodsAsked.Count == 2);
        await room.Screen.ClickAsync("Listeyi aç");

        var opened = Assert.IsType<OpenPutawayRequest>(Assert.Single(room.Sent));
        Assert.Equal((Shop, 2m), (opened.BranchId, opened.Lines!.Single().Quantity));
    }

    /// <summary>Two locations; the depot's goods may come late. Whatever is sent is kept, and its answer lost.</summary>
    private sealed class Room : IAsyncDisposable
    {
        public Room() => Screen = ComponentRenderer.CreateFor([PutawayPermissions.View, PutawayPermissions.Perform], services =>
        {
            services.AddSingleton<NavigationManager>(new TransferScreenTests.Navigation());
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
            services.AddSingleton<IPreferenceStore>(Store);
            services.AddSingleton(Fake.Of<IPutawayClient>(PutawayAsync));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IInventoryClient>(async (name, args) =>
            {
                if (name == nameof(IInventoryClient.GetBinBranchesAsync))
                {
                    return ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depot, "DEPO", "Depo", true, 2, 2), new(Shop, "MGZ", "Mağaza", true, 1, 1)]);
                }

                Assert.Equal(nameof(IInventoryClient.ResolveBinAsync), name);
                await Lookup;
                BinInfo[] shelves = SuggestedIsThere ? [Suggested, Scanned] : [Scanned];
                return shelves.FirstOrDefault(b => BinLabel.Format(b.BranchCode, b.Code) == (string)args[0]!) is { } found
                    ? ApiResult<BinInfo>.Success(found) : ApiResult<BinInfo>.Failed(["Raf bulunamadı."]);
            }));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(
                ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgah", Channels.Computer, Depot)))));
        });

        public ComponentRenderer Screen { get; }

        /// <summary>What the browser keeps of the choices.</summary>
        public SlowStore Store { get; } = new();

        public bool SuggestedIsThere { get; init; } = true;

        public Task Lookup { get; set; } = Task.CompletedTask;

        public Task SlowGoods { get; set; } = Task.CompletedTask;

        public List<Guid> GoodsAsked { get; } = [];

        public List<object> Sent { get; } = [];

        public Task ShowAsync<T>(Dictionary<string, object?> parameters) where T : IComponent => Screen.ShowAsync<T>(parameters);

        public Task ChooseLocationAsync(Guid location) =>
            Screen.RunAsync(() => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(location));

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 500 && !done(); i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
        }

        private async Task<object> PutawayAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IPutawayClient.GetIncomingAsync):
                    var branch = (Guid)args[0]!;
                    GoodsAsked.Add(branch);
                    await (branch == Depot ? SlowGoods : Task.CompletedTask);
                    var there = branch == Depot ? 9m : 2m;
                    return ApiResult<IncomingGoods>.Success(new IncomingGoods(branch, branch == Depot ? "DEPO" : "MGZ", DocumentRef.None,
                        [new(Product.ProductId, "RLM-1", "6205", Product.BaseUnitId, "Adet", Condition, "Kutulu", there, 0, there, null, null)]));
                case nameof(IPutawayClient.GetAsync):
                    return ApiResult<PutawayDetail>.Success(new PutawayDetail(
                        new PutawayListItem(List, "RL-000001", Depot, "DEPO", DocumentRef.None, default, null, true, null, null, null, 1, 5, 0, 5, null),
                        [new PutawayLine(Guid.NewGuid(), 1, Product.ProductId, "RLM-1", "6205", Product.BaseUnitId, "Adet", Condition, "Kutulu", 5, 0, 5, 5,
                            Suggested.Id, Suggested.Code, "AA01", true, [], [])]));
                case nameof(IPutawayClient.OpenAsync):
                    Sent.Add(args[0]!);
                    return new ApiResult<PutawayDetail> { Errors = ["Sunucu yanıt vermedi."], NoAnswer = true };
                case nameof(IPutawayClient.ShelveAsync):
                    Sent.Add(args[2]!);
                    return new ApiResult<ShelveResult> { Errors = ["Sunucu yanıt vermedi."], NoAnswer = true };
                default:
                    throw new NotSupportedException(name);
            }
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
