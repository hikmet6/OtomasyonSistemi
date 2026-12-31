using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>Stok Giriş when a product is chosen before the storage conditions were read: the default comes with them, and only where nothing was chosen (SOLID-11 web-c).</summary>
public sealed class StockEntryConditionTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly StorageConditionInfo Boxed = new(Guid.NewGuid(), "Kutulu", 1, true, false, true);
    private static readonly StorageConditionInfo Open = new(Guid.NewGuid(), "Açık", 2, false, false, true);
    private static readonly ProductStockForm Tracked = new(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false);
    private static readonly ProductStockForm Untracked = Tracked with { ProductId = Guid.NewGuid(), TracksStorageCondition = false };

    [Fact]
    public async Task The_default_is_filled_in_when_the_conditions_come_after_the_product()
    {
        var (conditions, shelves) = (new TaskCompletionSource(), new TaskCompletionSource());
        shelves.SetResult();
        await using var screen = Screen(() => conditions.Task, () => shelves.Task);
        var root = await screen.BeginAsync<StockEntryPage>();
        await screen.ClickAsync("Satır ekle");
        await screen.ClickAsync("Satır ekle");
        await ChooseAsync(screen, 0, Tracked);
        await ChooseAsync(screen, 1, Untracked);
        Assert.Equal([null], Chosen(screen));

        conditions.SetResult();
        await root.QuiescenceTask;
        Assert.Equal([Boxed.Id], Chosen(screen));

        // The card without conditions and the empty line were given none: a card chosen there later starts as always.
        await ChooseAsync(screen, 1, Tracked);
        await ChooseAsync(screen, 2, Untracked);
        Assert.Equal([Boxed.Id, Boxed.Id], Chosen(screen));
    }

    [Fact]
    public async Task What_the_user_chose_meanwhile_stays()
    {
        var shelves = new TaskCompletionSource();
        await using var screen = Screen(() => Task.CompletedTask, () => shelves.Task);
        var root = await screen.BeginAsync<StockEntryPage>();
        await ChooseAsync(screen, 0, Tracked);
        await screen.RunAsync(() => Boxes(screen).Single().ValueChanged.InvokeAsync(Open.Id));

        shelves.SetResult();
        await root.QuiescenceTask;
        Assert.Equal([Open.Id], Chosen(screen));
    }

    /// <summary>The conditions could not be read with the locations, and are there when these are read again.</summary>
    [Fact]
    public async Task The_default_is_filled_in_when_the_conditions_are_read_at_the_second_try()
    {
        var fails = true;
        await using var screen = Screen(() => Task.CompletedTask, () => Task.CompletedTask, () => fails);
        await screen.ShowAsync<StockEntryPage>([]);
        await ChooseAsync(screen, 0, Tracked);
        Assert.Equal([null], Chosen(screen));

        fails = false;
        await screen.ClickAsync("Yeniden dene");
        Assert.Equal([Boxed.Id], Chosen(screen));
    }

    private static List<MudSelect<Guid?>> Boxes(ComponentRenderer screen) => [.. screen.Parts<MudSelect<Guid?>>().Where(s => s.Label == "Muhafaza durumu")];

    private static List<Guid?> Chosen(ComponentRenderer screen) => [.. Boxes(screen).Select(b => b.GetState(s => s.Value))];

    private static Task ChooseAsync(ComponentRenderer screen, int line, ProductStockForm product) =>
        screen.RunAsync(() => screen.Parts<ProductPicker>()[line].ValueChanged.InvokeAsync(product));

    private static ComponentRenderer Screen(Func<Task> conditions, Func<Task> shelves, Func<bool>? fails = null) =>
        ComponentRenderer.CreateFor([InventoryPermissions.StockEntryCreate], services =>
        {
            services.AddSingleton(Fake.Of<IInventoryClient>(async (name, _) =>
            {
                switch (name)
                {
                    case nameof(IInventoryClient.GetBinBranchesAsync):
                        return Answer<IReadOnlyList<BinBranchSummary>>([new(Depot, "DEPO", "Depo", true, 1, 1)]);
                    case nameof(IInventoryClient.GetStorageConditionsAsync):
                        await conditions();
                        return Answer<IReadOnlyList<StorageConditionInfo>>([Boxed, Open]);
                    case nameof(IInventoryClient.GetBinsAsync):
                        await shelves();
                        return ApiResult<IReadOnlyList<BinInfo>>.Success([]);
                    default:
                        throw new NotSupportedException(name);
                }
            }));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));

            ApiResult<T> Answer<T>(T value) => fails?.Invoke() == true ? ApiResult<T>.Failed(["Bağlantı yok."]) : ApiResult<T>.Success(value);
        });
}
