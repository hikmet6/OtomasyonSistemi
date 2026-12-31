using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Scanning;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Storage conditions or reasons that could not be read leave a form with an empty list: the form says so (SOLID-10 follow-up),
/// and goods that have a condition keep it. "Rafa Geri Al" and its windows are in <see cref="PutBackScreenTests"/>.
/// </summary>
public sealed class UnreadListTests
{
    private const string Conditions = "Muhafaza durumları okunamadı: Bağlantı yok.";
    private const string Reasons = "Gerekçeler okunamadı: Bağlantı yok.";
    private const string GivenDefault = "varsayılan durumla kaydedilir";

    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Open = Guid.NewGuid();
    private static readonly BinInfo Shelf = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly BinInfo Damaged = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
    private static readonly ProductStockForm Tracked = new(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false);
    private static readonly ProductStockForm Untracked = Tracked with { ProductId = Guid.NewGuid(), TracksStorageCondition = false };

    [Fact]
    public async Task Every_operation_page_that_shows_conditions_says_that_they_could_not_be_read()
    {
        Assert.Equal(1, Times(Conditions, await OpenedAsync<ConditionChangePage>(InventoryPermissions.StockConditionChange)));
        Assert.Equal(1, Times(Conditions, await OpenedAsync<StockMovePage>(InventoryPermissions.StockMoveMove)));
        Assert.Equal(1, Times(Conditions, await OpenedAsync<StockExitPage>(InventoryPermissions.StockExitSell)));
        Assert.Equal(1, Times(Conditions, await OpenedAsync<QuickOperationPage>(InventoryPermissions.StockMoveMove)));
        Assert.Equal(1, Times(Conditions, await OpenedAsync<DamagedPage>(InventoryPermissions.DamagedMark)));
    }

    [Fact]
    public async Task A_form_that_asks_for_a_reason_says_that_the_reasons_could_not_be_read()
    {
        Assert.Equal(1, Times(Reasons, await OpenedAsync<StockEntryPage>(InventoryPermissions.StockEntryAdjust)));
        Assert.Equal(1, Times(Reasons, await OpenedAsync<StockMovePage>(InventoryPermissions.StockMoveCorrect)));
        Assert.Equal(1, Times(Reasons, await OpenedAsync<StockExitPage>(InventoryPermissions.StockExitWaste)));
        Assert.Equal(1, Times(Reasons, await OpenedAsync<DamagedPage>(InventoryPermissions.DamagedMark)));
    }

    /// <summary>The pages that only read stock name, color or filter by the conditions.</summary>
    [Fact]
    public async Task Every_stock_page_that_shows_conditions_says_that_they_could_not_be_read()
    {
        string[] sees = [InventoryPermissions.StockView, InventoryPermissions.BinsView];
        Assert.Equal(1, Times(Conditions, await OpenedAsync<BinQueryPage>(sees)));
        Assert.Equal(1, Times(Conditions, await OpenedAsync<ProductSearchPage>(sees)));
        Assert.Equal(1, Times(Conditions, await OpenedAsync<StockStatusPage>(sees)));
        Assert.Equal(1, Times(Conditions, await OpenedAsync<OpenPackagingPage>(sees)));
    }

    /// <summary>Who may not see stock is never given the conditions, and finds no stock in the results: nothing went wrong.</summary>
    [Fact]
    public async Task The_product_search_without_stock_does_not_speak_of_conditions() =>
        Assert.DoesNotContain("Muhafaza", await OpenedAsync<ProductSearchPage>(CatalogPermissions.ProductsView), StringComparison.Ordinal);

    /// <summary>A form without a reason box is not held up by a list it does not show.</summary>
    [Fact]
    public async Task A_form_without_a_reason_does_not_speak_of_reasons()
    {
        Assert.DoesNotContain("Gerekçeler", await OpenedAsync<StockMovePage>(InventoryPermissions.StockMoveMove, InventoryPermissions.StockMoveCorrect), StringComparison.Ordinal);
        Assert.DoesNotContain("Gerekçeler", await OpenedAsync<StockExitPage>(InventoryPermissions.StockExitSell, InventoryPermissions.StockExitWaste), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_quick_waste_says_that_the_reasons_could_not_be_read()
    {
        await using var screen = Screen(InventoryPermissions.StockExitWaste);
        var root = await screen.ShowAsync<QuickOperationPage>([]);
        await screen.RunAsync(() => screen.Parts<ScanButton>()[0].OnRead.InvokeAsync("AA01"));
        await ChooseAsync(screen, Tracked);
        Assert.DoesNotContain(Reasons, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await screen.ClickAsync("Fire");

        Assert.Equal(1, Times(Reasons, await screen.HtmlAsync(root)));
    }

    /// <summary>The box of a new line starts with the default condition; without the list it is empty and the server gives the default all the same.</summary>
    [Fact]
    public async Task A_stock_entry_says_that_the_goods_get_the_default_condition()
    {
        await using var screen = Screen(InventoryPermissions.StockEntryCreate);
        var root = await screen.ShowAsync<StockEntryPage>([]);
        await ChooseAsync(screen, Untracked);
        Assert.DoesNotContain(Conditions, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await ChooseAsync(screen, Tracked);

        var html = await screen.HtmlAsync(root);
        Assert.Equal((1, 1), (Times(Conditions, html), Times(GivenDefault, html)));
    }

    /// <summary>"Rafa geri al" of a row in Hasarlı draws no box it has no names for; the goods go back with the condition they have.</summary>
    [Fact]
    public async Task Goods_that_leave_the_damaged_area_keep_their_condition()
    {
        List<StockOperationRequest> sent = [];
        await using var screen = Screen([InventoryPermissions.DamagedRestore], sent);
        var root = await screen.ShowAsync<DamagedPage>([]);
        await screen.ClickAsync("Rafa geri al");
        Assert.DoesNotContain(Open.ToString(), await screen.HtmlAsync(root), StringComparison.Ordinal);

        await screen.RunAsync(() => screen.Parts<BinPicker>().Single().ValueChanged.InvokeAsync(Shelf));
        await screen.ClickAsync("Rafa geri al", first: false);

        Assert.Equal(Open, Assert.Single(Assert.Single(sent).Lines).ToConditionId);
    }

    [Fact]
    public async Task The_approval_of_a_count_says_that_the_reasons_could_not_be_read()
    {
        await using var screen = Screen(InventoryPermissions.CountsApprove);
        var html = await screen.HtmlAsync(await screen.ShowAsync<CountReviewPanel>(new() { [nameof(CountReviewPanel.CountId)] = Guid.NewGuid() }));

        Assert.Equal(1, Times(Reasons, html));
        Assert.True(screen.Button("Onayla ve düzelt").Disabled);
    }

    [Fact]
    public async Task A_count_says_that_the_conditions_could_not_be_read_and_a_changed_line_keeps_its_own()
    {
        await using var screen = Screen(InventoryPermissions.CountsView, InventoryPermissions.CountsPerform);
        var windows = await screen.ShowAsync<MudDialogProvider>([]);
        var root = await screen.ShowAsync<CountPage>(new() { [nameof(CountPage.Id)] = Guid.NewGuid() });
        await ChooseAsync(screen, Untracked);
        Assert.DoesNotContain(Conditions, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await ChooseAsync(screen, Tracked);
        var html = await screen.HtmlAsync(root);
        Assert.Equal((1, 1), (Times(Conditions, html), Times(GivenDefault, html)));

        Press(screen, "Düzenle");
        await KeepsItsConditionAsync(screen, windows);
    }

    [Fact]
    public async Task A_receipt_line_says_that_the_conditions_could_not_be_read_and_a_written_one_keeps_its_own()
    {
        await using var screen = Screen(InventoryPermissions.ReceivingView);
        var windows = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.ShowAsync<ReceiptDetailPage>(new() { [nameof(ReceiptDetailPage.Id)] = Guid.NewGuid() });

        _ = screen.ClickAsync("Satır ekle");
        await ShownAsync(screen);
        await ChooseAsync(screen, Tracked);
        var html = await screen.HtmlAsync(windows);
        Assert.Equal((1, 1), (Times(Conditions, html), Times(GivenDefault, html)));
        await screen.ClickAsync("Vazgeç");

        Press(screen, "Satırı düzenle");
        await KeepsItsConditionAsync(screen, windows);
    }

    /// <summary>The window names the condition the line has, and does not speak of the default.</summary>
    private static async Task KeepsItsConditionAsync(ComponentRenderer screen, HtmlRootComponent windows)
    {
        await ShownAsync(screen);
        var html = await screen.HtmlAsync(windows);
        Assert.Equal((1, 0), (Times(Conditions, html), Times(GivenDefault, html)));
        Assert.Equal(Open, screen.Parts<MudSelect<Guid?>>().Last(s => s.Label == "Muhafaza durumu").GetState(s => s.Value));
        Assert.Contains(screen.Parts<MudSelectItem<Guid?>>(), i => i.Value == Open);
    }

    private static void Press(ComponentRenderer screen, string name)
    {
        var button = screen.Parts<MudIconButton>().Single(b => b.UserAttributes.TryGetValue("aria-label", out var said) && said as string == name);
        _ = screen.RunAsync(() => button.OnClick.InvokeAsync(null)); // done only when its window closes
    }

    private static async Task ShownAsync(ComponentRenderer screen)
    {
        for (var i = 0; i < 100 && screen.Parts<MudDialogContainer>().Count != 1; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await screen.RunAsync(() => Task.CompletedTask);
        Assert.Single(screen.Parts<MudDialogContainer>());
    }

    private static int Times(string text, string html) => html.Split(text).Length - 1;

    private static Task ChooseAsync(ComponentRenderer screen, ProductStockForm product) =>
        screen.RunAsync(() => screen.Parts<ProductPicker>()[^1].ValueChanged.InvokeAsync(product));

    private static async Task<string> OpenedAsync<T>(params string[] permissions) where T : IComponent
    {
        await using var screen = Screen(permissions);
        return await screen.HtmlAsync(await screen.ShowAsync<T>([]));
    }

    private static ComponentRenderer Screen(params string[] permissions) => Screen(permissions, []);

    /// <summary>A server that answers everything but the lists of conditions and reasons.</summary>
    private static ComponentRenderer Screen(string[] permissions, List<StockOperationRequest> sent) => ComponentRenderer.CreateFor(permissions, services =>
    {
        var count = new CountListItem(Guid.NewGuid(), "SAY-000013", Depot, "DEPO", Shelf.Id, "AA01", CountStatus.Counting, default, null, null, 1, false, null);
        services.AddSupplyValueFromQueryProvider();
        services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
        services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => name switch
        {
            nameof(IInventoryClient.GetBinBranchesAsync) => Of<IReadOnlyList<BinBranchSummary>>([new(Depot, "DEPO", "Depo", true, 2, 2)]),
            nameof(IInventoryClient.GetStorageConditionsAsync) => Unread<IReadOnlyList<StorageConditionInfo>>(),
            nameof(IInventoryClient.GetBinsAsync) => Of<IReadOnlyList<BinInfo>>([Shelf, Damaged]),
            nameof(IInventoryClient.ResolveBinAsync) => Of(Shelf),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<IStockClient>((name, args) => name switch
        {
            nameof(IStockClient.GetStockBranchesAsync) => Of<IReadOnlyList<StockBranchSummary>>([]),
            nameof(IStockClient.GetBinContentsAsync) => Of(new BinContents(Damaged, 1,
                [new BinContentRow(Tracked.ProductId, "RLM-1", "6205", Tracked.BaseUnitId, Guid.NewGuid(), new DateOnly(2026, 1, 1), Open, 5, DocumentRef.None)])),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) =>
        {
            switch (name)
            {
                case nameof(IStockOperationsClient.GetFormAsync):
                    return Of(Tracked);
                case nameof(IStockOperationsClient.GetReasonsAsync):
                    return Unread<IReadOnlyList<StockReasonInfo>>();
                case nameof(IStockOperationsClient.PostAsync):
                    sent.Add((StockOperationRequest)args[1]!);
                    return Task.FromResult<object>(ApiResult<StockOperationResult>.Failed(["Kaydedilemedi."]));
                default:
                    throw new NotSupportedException(name);
            }
        }));
        services.AddSingleton(Fake.Of<ICountsClient>((name, _) => name switch
        {
            nameof(ICountsClient.GetAsync) => Of(new CountDetail(count, null, [new CountLineInfo(Guid.NewGuid(), Tracked.ProductId, "RLM-1", "6205", Open, "Açık", 3, Tracked.BaseUnitId, "Adet", null, null)])),
            nameof(ICountsClient.GetSummaryAsync) => Of(new CountSummary(1, 0, 0, true)),
            nameof(ICountsClient.GetReviewAsync) => Of(new CountReview(count, [], [new CountReviewRow(Tracked.ProductId, "RLM-1", "6205", Open, "Açık", Guid.NewGuid(), "Adet", 7, 5, -2)], "stamp", [])),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<ICountRoundsClient>((_, _) => Of(new CountRoundPage(0, []))));
        services.AddSingleton(Fake.Of<IReceiptsClient>((name, _) => name switch
        {
            nameof(IReceiptsClient.GetAsync) => Of(new ReceiptDetail(
                Guid.NewGuid(), "MK-000001", Depot, "DEPO", Guid.NewGuid(), "Tedarikçi", null, new DateOnly(2026, 12, 1), null, ReceiptStatus.AwaitingControl, "Kontrol bekliyor",
                null, null, null, null, null, null, DateTimeOffset.UnixEpoch, null, "v", true, false, ShowsPrice: false,
                [new ReceiptLineDetail(Guid.NewGuid(), 1, Tracked.ProductId, "RLM-1", "6205", "Adet", false, Open, "Açık", null, 10, null, null, "v")], [])),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
        services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => name switch
        {
            nameof(ICatalogClient.GetUnitsAsync) => Of<IReadOnlyList<UnitSummary>>([]),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<IReportsClient>((name, _) => name switch
        {
            nameof(IReportsClient.GetBranchesAsync) => Of<IReadOnlyList<ReportBranchInfo>>([]),
            nameof(IReportsClient.GetStockStatusAsync) => Of(new StockStatusList([], 0)),
            nameof(IReportsClient.GetOpenPackagingAsync) => Of(new OpenPackagingList([], 0)),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<IOrdersClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
    });

    private static Task<object> Of<T>(T value) => Task.FromResult<object>(ApiResult<T>.Success(value));

    private static Task<object> Unread<T>() => Task.FromResult<object>(ApiResult<T>.Failed(["Bağlantı yok."]));
}
