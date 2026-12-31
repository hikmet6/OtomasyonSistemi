using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Scanning;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// No refusal is swallowed (SOLID-10, F-bug-1): a field a form counts as "shown under its box" is said in the form itself while
/// that box is not drawn, and the product box says its message although a product is chosen.
/// </summary>
public sealed class SilentRefusalTests
{
    private const string Twin = "Bu ürün aynı lot ve muhafazayla 1. satırda var.";
    private const string NoCondition = "Muhafaza durumunu seçin.";
    private const string Unread = "Kart okunamadı.";

    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly BinInfo Shelf = new(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true);
    private static readonly ProductStockForm Bearing = new(Guid.NewGuid(), "RLM-1", "6204", true, Guid.NewGuid(), "Adet", false, [], false, false);
    private static readonly ProductStockForm Belt = Bearing with { ProductId = Guid.NewGuid(), InternalCode = "KYS-1", Designation = "SPB 2000" };

    [Fact]
    public async Task A_repeated_line_of_a_receipt_says_why_it_is_refused_until_another_product_is_chosen()
    {
        await using var screen = ReceiptScreen();
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ReceiptLineDialog>("Satır", new DialogParameters { ["Receipt"] = Receipt() }));
        await ChooseAsync(screen, Bearing);
        await screen.TypeAsync("Belgedeki miktar", "5");
        Assert.DoesNotContain(Twin, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await screen.ClickAsync("Kaydet");

        Assert.Equal(1, Times(Twin, await screen.HtmlAsync(root)));

        await ChooseAsync(screen, Belt);
        Assert.DoesNotContain(Twin, await screen.HtmlAsync(root), StringComparison.Ordinal); // it was about the other one

        await screen.ClickAsync("Kaydet");
        Assert.Equal(1, Times(Twin, await screen.HtmlAsync(root)));
    }

    /// <summary>A written line draws no product box: another lot may still make it a twin of the line above.</summary>
    [Fact]
    public async Task A_written_line_that_becomes_a_twin_says_so_too()
    {
        var line = new ReceiptLineDetail(Guid.NewGuid(), 2, Bearing.ProductId, "RLM-1", "6204", "Adet", false, null, null, null, 10, null, null, "v");
        await using var screen = ReceiptScreen();
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ReceiptLineDialog>("Satır", new DialogParameters { ["Receipt"] = Receipt(line), ["Line"] = line }));

        await screen.ClickAsync("Kaydet");

        Assert.Equal(1, Times(Twin, await screen.HtmlAsync(root)));
    }

    /// <summary>"Hasarlıya al" and "Ayır" have no target shelf to show the message under: Hasarlı itself is being counted.</summary>
    [Fact]
    public async Task A_quick_operation_says_that_its_target_area_is_being_counted()
    {
        const string counted = "Hasarlı sayımda; mal girişi ve çıkışı kilitli.";
        await using var screen = OperationScreen([InventoryPermissions.DamagedMark], Refused("lines[0].toBinId", counted));
        var root = await screen.ShowAsync<QuickOperationPage>([]);
        await screen.RunAsync(() => screen.Parts<ScanButton>()[0].OnRead.InvokeAsync("AA01"));
        await ChooseAsync(screen, Bearing);
        await screen.RunAsync(() => screen.Parts<QuantityField>().Single().QuantityChanged.InvokeAsync(1));
        await screen.ClickAsync("Hasarlıya al");
        await screen.ClickAsync("Hasarlıya al · kaydet");

        Assert.Equal(1, Times(counted, await screen.HtmlAsync(root)));
    }

    [Fact]
    public async Task A_quick_operation_says_that_the_card_of_a_row_could_not_be_read()
    {
        await using var screen = OperationScreen([InventoryPermissions.DamagedMark], Refused("x", "x"), cardUnread: "Kart okunamadı.");
        var root = await screen.ShowAsync<QuickOperationPage>([]);
        await screen.RunAsync(() => screen.Parts<ScanButton>()[0].OnRead.InvokeAsync("AA01"));

        await screen.TapAsync("RLM-1");

        Assert.Equal(1, Times("Kart okunamadı.", await screen.HtmlAsync(root)));
    }

    /// <summary>A row of the shelf brings its product along: unread, the form would only stay without one.</summary>
    [Fact]
    public async Task A_condition_change_says_that_the_card_of_a_row_could_not_be_read()
    {
        await using var screen = OperationScreen([InventoryPermissions.StockConditionChange], Refused("x", "x"), cardUnread: Unread);
        await SaysUnreadUntilAnotherCardAsync(screen, await screen.ShowAsync<ConditionChangePage>([]));
    }

    [Fact]
    public async Task A_move_says_that_the_card_of_a_row_could_not_be_read()
    {
        await using var screen = OperationScreen([InventoryPermissions.StockMoveMove], Refused("x", "x"), cardUnread: Unread);
        await SaysUnreadUntilAnotherCardAsync(screen, await screen.ShowAsync<StockMovePage>([]));
    }

    private static async Task SaysUnreadUntilAnotherCardAsync(ComponentRenderer screen, HtmlRootComponent root)
    {
        await screen.RunAsync(() => screen.Parts<BinPicker>()[0].ValueChanged.InvokeAsync(Shelf)); // its only row comes chosen
        Assert.Equal(1, Times(Unread, await screen.HtmlAsync(root)));

        await ChooseAsync(screen, Belt);
        Assert.DoesNotContain(Unread, await screen.HtmlAsync(root), StringComparison.Ordinal);
    }

    /// <summary>
    /// A line whose card is not read draws neither its condition nor its lot, and saved like that a tracked card would silently
    /// get the default condition: the window says so, and sends the condition the line has.
    /// </summary>
    [Fact]
    public async Task A_written_line_says_that_its_card_could_not_be_read_and_keeps_its_condition()
    {
        var condition = Guid.NewGuid();
        List<SaveReceiptLineRequest> sent = [];
        var line = new ReceiptLineDetail(Guid.NewGuid(), 2, Bearing.ProductId, "RLM-1", "6204", "Adet", false, condition, "Açık", null, 10, null, null, "v");
        await using var screen = ReceiptScreen(cardUnread: Unread, sent);
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ReceiptLineDialog>("Satır", new DialogParameters { ["Receipt"] = Receipt(line), ["Line"] = line }));

        Assert.Equal(1, Times(Unread, await screen.HtmlAsync(root)));

        await screen.ClickAsync("Kaydet");
        Assert.Equal(condition, Assert.Single(sent).ConditionId);
    }

    /// <summary>The card began to track its condition after it was chosen here: the form still draws no box for it.</summary>
    [Fact]
    public async Task A_stock_entry_says_a_condition_it_has_no_box_for()
    {
        await using var screen = OperationScreen([InventoryPermissions.StockEntryCreate], Refused("lines[0].toConditionId", NoCondition));
        var root = await screen.ShowAsync<StockEntryPage>([]);
        await ChooseAsync(screen, Bearing);

        await screen.ClickAsync("Kaydet");

        Assert.Equal(1, Times($"Satır 1: {NoCondition}", await screen.HtmlAsync(root)));
    }

    [Fact]
    public async Task A_stock_entry_says_a_condition_under_its_box_when_it_has_one()
    {
        await using var screen = OperationScreen([InventoryPermissions.StockEntryCreate], Refused("lines[0].toConditionId", NoCondition));
        var root = await screen.ShowAsync<StockEntryPage>([]);
        await ChooseAsync(screen, Bearing with { TracksStorageCondition = true });

        await screen.ClickAsync("Kaydet");

        var html = await screen.HtmlAsync(root);
        Assert.Contains(NoCondition, html, StringComparison.Ordinal);
        Assert.DoesNotContain($"Satır 1: {NoCondition}", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_counted_line_says_a_condition_it_has_no_box_for()
    {
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<ICountsClient>((_, _) => Task.FromResult<object>(ApiResult<CountDetail>.Failed(Refused("conditionId", NoCondition)))));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<ProductStockForm>.Success(Bearing))));
        });
        var line = new CountLineInfo(Guid.NewGuid(), Bearing.ProductId, "RLM-1", "6204", Guid.NewGuid(), "Kutulu", 3, Bearing.BaseUnitId, "Adet", null, null);
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ChangeCountLineDialog>("Satır", new DialogParameters { ["CountId"] = Guid.NewGuid(), ["Line"] = line }));

        await screen.ClickAsync("Kaydet");

        Assert.Equal(1, Times(NoCondition, await screen.HtmlAsync(root)));
    }

    private static int Times(string text, string html) => html.Split(text).Length - 1;

    private static ApiResult Refused(string field, string message) =>
        new() { Errors = [message], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = [message] } };

    private static Task ChooseAsync(ComponentRenderer screen, ProductStockForm? product) =>
        screen.RunAsync(() => screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(product));

    private static ReceiptDetail Receipt(params ReceiptLineDetail[] lines) => new(
        Guid.NewGuid(), "MK-000001", Branch, "DEPO", Guid.NewGuid(), "Tedarikçi", null, new DateOnly(2026, 12, 1), null, ReceiptStatus.AwaitingControl, "Kontrol bekliyor",
        null, null, null, null, null, null, DateTimeOffset.UnixEpoch, null, "v", true, false, ShowsPrice: false, lines, []);

    private static ComponentRenderer ReceiptScreen(string? cardUnread = null, List<SaveReceiptLineRequest>? sent = null) => ComponentRenderer.CreateFor([], services =>
    {
        // Each answer has a text of its own, as each one read from the server does.
        services.AddSingleton(Fake.Of<IReceiptsClient>((_, args) =>
        {
            sent?.Add((SaveReceiptLineRequest)args[2]!);
            return Task.FromResult<object>(ApiResult<ReceiptDetail>.Failed(Refused("productId", new string(Twin))));
        }));
        services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) =>
            Task.FromResult<object>(cardUnread is null ? ApiResult<ProductStockForm>.Success(Bearing) : ApiResult<ProductStockForm>.Failed([cardUnread]))));
        services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(Fake.Of<ISearchClient>((name, _) => throw new NotSupportedException(name)));
    });

    private static ComponentRenderer OperationScreen(string[] permissions, ApiResult refusal, string? cardUnread = null) => ComponentRenderer.CreateFor(permissions, services =>
    {
        services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
        {
            nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Branch, "DEPO", "Merkez Depo", true, 2, 2)]),
            nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([new(Guid.NewGuid(), "Kutulu", 1, true, false, true)]),
            nameof(IInventoryClient.GetBinsAsync) => ApiResult<IReadOnlyList<BinInfo>>.Success([Shelf]),
            nameof(IInventoryClient.ResolveBinAsync) => ApiResult<BinInfo>.Success(Shelf),
            _ => throw new NotSupportedException(name),
        })));
        services.AddSingleton(Fake.Of<IStockClient>((name, _) => Task.FromResult<object>(name switch
        {
            nameof(IStockClient.GetBinContentsAsync) => ApiResult<BinContents>.Success(new BinContents(Shelf, 1,
                [new BinContentRow(Bearing.ProductId, "RLM-1", "6204", Bearing.BaseUnitId, Guid.NewGuid(), new DateOnly(2026, 1, 1), Guid.NewGuid(), 5, DocumentRef.None)])),
            _ => throw new NotSupportedException(name),
        })));
        services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => Task.FromResult<object>(name switch
        {
            nameof(IStockOperationsClient.GetFormAsync) => cardUnread is null ? ApiResult<ProductStockForm>.Success(Bearing) : ApiResult<ProductStockForm>.Failed([cardUnread]),
            nameof(IStockOperationsClient.PostAsync) => ApiResult<StockOperationResult>.Failed(refusal),
            _ => throw new NotSupportedException(name),
        })));
        services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
        services.AddSingleton(Fake.Of<IOrdersClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
    });
}
