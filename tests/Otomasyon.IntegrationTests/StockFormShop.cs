using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>The forms that ask before something filled in is lost.</summary>
public enum StockForm
{
    Entry,
    Exit,
    Move,
    Order,
}

/// <summary>What of a form is filled in.</summary>
public enum Filled
{
    Product,
    Quantity,
    Party,

    /// <summary>A quantity nobody can read: the page has no value of it.</summary>
    Unread,
}

/// <summary>A shop with one location and one product behind the four stock forms, for the tests that leave them. The desktop's tests use it too.</summary>
internal sealed class StockFormShop(StockForm form)
{
    public const string Question = "Forma girdikleriniz kaydedilmedi; devam ederseniz silinirler.";
    public const string Leave = "Kaydetmeden çık";
    public const string Stay = "Vazgeç";

    /// <summary>The question of a form that was sent and of which nobody knows yet what became.</summary>
    public const string UnknownTitle = "Sonucu bilinmeyen kayıt";
    public const string UnknownQuestion = "Form kaydedilmiş olabilir; şimdi çıkarsanız sonucunu burada göremezsiniz. Yeniden girmeden önce kaydedilip kaydedilmediğine bakın. Yine de çıkılsın mı?";
    public const string UnknownLeave = "Çık";

    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly ProductStockForm Card = new(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], false, false);
    private static readonly PartyListItem Party = new(Guid.NewGuid(), "C-1", "Çelik Makina", PartyKind.Company, true, true, true);

    public Guid Order { get; } = Guid.NewGuid();

    /// <summary>What the server answers a save with; null writes it.</summary>
    public string? Refusal { get; set; }

    /// <summary>The save got no answer: it may be written.</summary>
    public bool Silent { get; set; }

    /// <summary>A location besides the one the form starts at.</summary>
    public Guid? Second { get; init; }

    public static Guid First => Branch;

    /// <summary>A save is answered once this is done.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    /// <summary>How many saves the server got.</summary>
    public int Saves { get; private set; }

    public static StockReasonInfo Reason { get; } = new(Guid.NewGuid(), "Kırık", default, false, 1, true);

    public static BinInfo Shelf { get; } = new(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true);

    public static string[] Permissions { get; } =
    [
        InventoryPermissions.StockEntryCreate, InventoryPermissions.StockEntryAdjust, InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsCreate,
        InventoryPermissions.StockExitWaste, InventoryPermissions.StockMoveMove, InventoryPermissions.StockMoveCorrect,
    ];

    public string Address => form switch { StockForm.Entry => "/stok-giris", StockForm.Exit => "/stok-cikis", StockForm.Move => "/raf-tasi", _ => "/siparisler/yeni" };

    /// <summary>What can be filled in on a form; goods moved between shelves have no party.</summary>
    public static IEnumerable<(StockForm Form, Filled What)> Cases =>
        from form in Enum.GetValues<StockForm>()
        from what in Enum.GetValues<Filled>()
        where (form, what) != (StockForm.Move, Filled.Party)
        select (form, what);

    public void AddTo(IServiceCollection services)
    {
        services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
        {
            nameof(IInventoryClient.GetBinBranchesAsync) => Of<IReadOnlyList<BinBranchSummary>>(
                [new(Branch, "DEPO", "Merkez Depo", true, 2, 2), .. Second is { } second ? [new BinBranchSummary(second, "MGZ", "Mağaza", true, 1, 1)] : Array.Empty<BinBranchSummary>()]),
            nameof(IInventoryClient.GetStorageConditionsAsync) => Of<IReadOnlyList<StorageConditionInfo>>([]),
            nameof(IInventoryClient.GetBinsAsync) => Of<IReadOnlyList<BinInfo>>([new(Guid.NewGuid(), Branch, "DEPO", BinKind.Reserved, "AYRILANLAR", null, true, true)]),
            _ => throw new NotSupportedException(name),
        })));
        services.AddSingleton(Fake.Of<IStockClient>((_, _) => Task.FromResult<object>(ApiResult<ProductStockDetail>.Failed(["okunamadı"]))));
        services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(Of(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgah", default, Branch)))));
        services.AddSingleton(Fake.Of<IStockOperationsClient>(async (name, _) => name switch
        {
            nameof(IStockOperationsClient.GetReasonsAsync) => Of<IReadOnlyList<StockReasonInfo>>([Reason]),
            nameof(IStockOperationsClient.SuggestAsync) => Of<IReadOnlyList<PickSuggestionInfo>>([]),
            nameof(IStockOperationsClient.GetLastSalePriceAsync) => Of(new LastSalePriceResult(null)),
            nameof(IStockOperationsClient.PostAsync) => await AnswerAsync(Written),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<IOrdersClient>(async (name, _) => name == nameof(IOrdersClient.CreateAsync)
            ? await AnswerAsync(new OrderOperationResult(
                new OrderDetail(new OrderListItem(Order, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Branch, "DEPO", Party.Id, Party.Code, Party.Title, default, null, false, true, 1, null), []), Written))
            : throw new NotSupportedException(name)));
    }

    public Task FillAsync(ComponentRenderer screen, Filled what) => what switch
    {
        Filled.Product => screen.RunAsync(() => screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(Card)),
        Filled.Party => screen.RunAsync(() => screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(Party)),
        _ => screen.TypeAsync("Miktar", what == Filled.Quantity ? "2" : "iki"),
    };

    /// <summary>Everything that counts, and the save.</summary>
    public async Task FillAndSaveAsync(ComponentRenderer screen)
    {
        foreach (var what in Cases.Where(c => c.Form == form && c.What != Filled.Unread).Select(c => c.What))
        {
            await FillAsync(screen, what);
        }

        await screen.RunAsync(() => screen.Parts<MudButton>().Single(b => b.Class?.Contains("op-save", StringComparison.Ordinal) == true).OnClick.InvokeAsync(new()));
    }

    /// <summary>What counts of the form as it stands now.</summary>
    public static (Guid? Product, decimal? Quantity, Guid? Party) On(ComponentRenderer screen) =>
        (screen.Parts<ProductPicker>().Single().Value?.ProductId, screen.Parts<QuantityField>().Single().Quantity, screen.Parts<PartyPicker>().SingleOrDefault()?.Value?.Id);

    private static StockOperationResult Written => new(Guid.NewGuid(), false, []);

    private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

    private async Task<ApiResult<T>> AnswerAsync<T>(T value)
    {
        Saves++;
        await Gate;
        return Silent ? ApiResult<T>.Failed(new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true })
            : Refusal is { } refusal ? ApiResult<T>.Failed([refusal]) : Of(value);
    }
}
