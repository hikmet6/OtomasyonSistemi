using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Catalog;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The window of a new card whose answer was lost: the same form goes again under its key and finds its card, and both places that
/// open the window go on with that card as with a new one.
/// </summary>
public sealed class NewCardRepeatScreenTests
{
    private const string Unreached = "Sunucuya ulaşılamadı.";

    /// <summary>A barcode typed but not added counts as part of the form from the first press on. An edit has its version instead of a key.</summary>
    [Fact]
    public async Task A_new_card_whose_answer_was_lost_goes_again_with_the_same_key_and_a_changed_one_with_another()
    {
        await using var place = new Place { Lost = 3 };
        await place.OpenAsync(null);
        await place.FillAsync("6204 ZZ");
        await place.Screen.TypeAsync("Barkod", "8690001");
        await place.SaveAsync();
        await place.SaveAsync();
        await place.Screen.TypeAsync("Not", "Raf AB01");
        await place.SaveAsync();

        var keys = place.Sent.Select(r => r.IdempotencyKey).ToList();
        Assert.Equal(3, keys.Count);
        Assert.Matches("^[0-9a-f]{32}$", keys[0]);
        Assert.Equal(keys[0], keys[1]);
        Assert.NotEqual(keys[1], keys[2]);
        Assert.All(place.Sent, r => Assert.Equal(["8690001"], r.Barcodes));

        await place.Screen.ClickAsync("Vazgeç");
        await place.OpenAsync(place.Cards[0]);
        await place.SaveAsync();
        Assert.Null(place.Sent[^1].IdempotencyKey);
    }

    [Fact]
    public async Task A_double_click_sends_a_new_card_once()
    {
        var answer = new TaskCompletionSource();
        await using var place = new Place { Answer = answer.Task };
        await place.OpenAsync(null);
        await place.FillAsync("6204 ZZ");

        var save = place.Screen.Button("Kaydet");
        Task first = Task.CompletedTask, second = Task.CompletedTask;
        await place.Screen.RunAsync(() =>
        {
            (first, second) = (save.OnClick.InvokeAsync(new()), save.OnClick.InvokeAsync(new()));
            return Task.CompletedTask;
        });
        answer.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Single(place.Sent);
    }

    [Fact]
    public async Task The_cards_page_takes_the_answer_of_the_second_try_as_a_new_card()
    {
        await using var place = new Place { Lost = 1 };
        await place.DialogsAsync();
        await place.Screen.ShowAsync<ProductsPage>([]);
        var pressed = await place.PressNewCardAsync();
        await place.FillAsync("6204 ZZ");
        await place.SaveAsync();
        Assert.Contains(Unreached, await place.WindowsAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Said());

        await place.SaveAsync();
        await pressed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Single(place.Cards);
        Assert.Equal(["Stok kartı oluşturuldu."], place.Said());
        Assert.Equal(2, place.Listed); // once to open the page, once after the window
        Assert.Empty(place.Screen.Parts<ProductFormDialog>());
    }

    [Fact]
    public async Task A_receipt_line_takes_the_card_of_the_second_try()
    {
        await using var place = new Place { Lost = 1 };
        await place.DialogsAsync();
        await place.Screen.RunAsync(() => place.Screen.Service<IDialogService>().ShowAsync<ReceiptLineDialog>("Satır", new DialogParameters { ["Receipt"] = Receipt }));
        var pressed = await place.PressNewCardAsync();
        await place.FillAsync("6204 ZZ");
        await place.SaveAsync();
        await place.SaveAsync();
        await pressed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await place.Screen.TypeAsync("Belgedeki miktar", "5");
        await place.SaveAsync();

        Assert.Equal(Assert.Single(place.Cards).Id, Assert.Single(place.Lines).ProductId);
    }

    private static readonly ReceiptDetail Receipt = new(
        Guid.NewGuid(), "MK-000001", Guid.NewGuid(), "DEPO", Guid.NewGuid(), "Tedarikçi", null, new DateOnly(2026, 12, 1), null, ReceiptStatus.AwaitingControl, "Kontrol bekliyor",
        null, null, null, null, null, null, DateTimeOffset.UnixEpoch, null, "v", true, false, ShowsPrice: false, [], []);

    /// <summary>A server that keeps the cards it makes: the same key answers the same card, and without a key every request makes one.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private static readonly CategorySummary Bearings = new(Guid.NewGuid(), null, "Rulman", "RLM", false, null, EquivalenceMode.Automatic, []);
        private static readonly BrandSummary Skf = new(Guid.NewGuid(), "SKF", true);
        private static readonly UnitSummary Piece = new(Guid.NewGuid(), "Adet", "ad");

        private readonly Dictionary<string, ProductSummary> byKey = [];
        private HtmlRootComponent? windows;

        public Place() => Screen = ComponentRenderer.CreateFor([CatalogPermissions.ProductsView, CatalogPermissions.ProductsManage], services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg);
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(System.Reflection.DispatchProxy.Create<IFileDownloader, FieldMessageTests.NoCalls>());
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IEquivalenceClient>((_, _) => Task.FromResult<object>(ApiResult<ProductEquivalents>.Failed(["okunamadı"]))));
            services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Of<IReadOnlyList<BranchInfo>>([])));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, args) =>
            {
                var card = Cards.Single(c => c.Id == (Guid)args[0]!);
                return Of(new ProductStockForm(card.Id, card.InternalCode, card.Designation, true, card.UnitId, "Adet", false, [], false, false));
            }));
            services.AddSingleton(Fake.Of<IReceiptsClient>((_, args) =>
            {
                Lines.Add((SaveReceiptLineRequest)args[2]!);
                return Of(Receipt);
            }));
            services.AddSingleton(Fake.Of<ICatalogClient>(async (name, args) =>
            {
                switch (name)
                {
                    case nameof(ICatalogClient.GetCategoriesAsync):
                        return await Of<IReadOnlyList<CategorySummary>>([Bearings]);
                    case nameof(ICatalogClient.GetBrandsAsync):
                        return await Of<IReadOnlyList<BrandSummary>>([Skf]);
                    case nameof(ICatalogClient.GetUnitsAsync):
                        return await Of<IReadOnlyList<UnitSummary>>([Piece]);
                    case nameof(ICatalogClient.SearchBaseCodesAsync):
                        return await Of<IReadOnlyList<BaseCodeSummary>>([]);
                    case nameof(ICatalogClient.SearchProductsAsync):
                        Listed++;
                        return await Of<IReadOnlyList<ProductSummary>>([.. Cards]);
                    case nameof(ICatalogClient.UpdateProductAsync):
                        Sent.Add((SaveProductRequest)args[1]!);
                        return ApiResult<ProductSummary>.Success(Cards[0]);
                    case nameof(ICatalogClient.CreateProductAsync):
                        var card = Make((SaveProductRequest)args[0]!);
                        await Answer;
                        return Lost-- > 0
                            ? ApiResult<ProductSummary>.Failed(new ApiResult { Errors = [Unreached], NoAnswer = true })
                            : ApiResult<ProductSummary>.Success(card);
                    default:
                        throw new NotSupportedException(name);
                }
            }));
        });

        public ComponentRenderer Screen { get; }

        /// <summary>How many of the next answers never come.</summary>
        public int Lost { get; set; }

        /// <summary>A new card is answered once this is done.</summary>
        public Task Answer { get; init; } = Task.CompletedTask;

        public List<SaveProductRequest> Sent { get; } = [];

        /// <summary>The cards there are.</summary>
        public List<ProductSummary> Cards { get; } = [];

        public List<SaveReceiptLineRequest> Lines { get; } = [];

        /// <summary>How often the page has read its list.</summary>
        public int Listed { get; private set; }

        private ProductSummary Make(SaveProductRequest form)
        {
            Sent.Add(form);
            if (form.IdempotencyKey is { } key && byKey.TryGetValue(key, out var before))
            {
                return before;
            }

            var card = new ProductSummary(
                Guid.NewGuid(), $"RLM-{Cards.Count + 1:D6}", Bearings.Id, null, form.BrandId, form.Designation, form.Designation, form.Name ?? form.Designation, form.UnitId,
                TrackingType.None, null, null, null, form.Note, true, form.Barcodes!, [], [], [], DateTimeOffset.UnixEpoch, null, [1]);
            Cards.Add(card);
            if (form.IdempotencyKey is { } used)
            {
                byKey.Add(used, card);
            }

            return card;
        }

        private static Task<object> Of<T>(T value) => Task.FromResult<object>(ApiResult<T>.Success(value));

        public async Task DialogsAsync()
        {
            if (windows is null)
            {
                await Screen.ShowAsync<MudPopoverProvider>([]);
                windows = await Screen.ShowAsync<MudDialogProvider>([]);
            }
        }

        public async Task OpenAsync(ProductSummary? card)
        {
            await DialogsAsync();
            await Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<ProductFormDialog>("Kart", new DialogParameters
            {
                [nameof(ProductFormDialog.Product)] = card, [nameof(ProductFormDialog.Categories)] = new[] { Bearings },
                [nameof(ProductFormDialog.Brands)] = new[] { Skf }, [nameof(ProductFormDialog.Units)] = new[] { Piece },
            }));
        }

        /// <summary>Presses "Yeni kart"; the press ends with the window it opens.</summary>
        public async Task<Task> PressNewCardAsync()
        {
            var pressed = Screen.ClickAsync("Yeni kart");
            for (var i = 0; i < 200 && Screen.Parts<ProductFormDialog>().Count == 0; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            return pressed;
        }

        /// <summary>What a card cannot do without; the window lies over the page, so its boxes are the last ones.</summary>
        public async Task FillAsync(string designation)
        {
            foreach (var (label, id) in new[] { ("Kategori", Bearings.Id), ("Marka", Skf.Id), ("Temel birim", Piece.Id) })
            {
                await Screen.RunAsync(() => Screen.Parts<MudSelect<Guid?>>().Last(s => s.Label == label).ValueChanged.InvokeAsync(id));
            }

            await Screen.RunAsync(() => Screen.Parts<MudTextField<string>>().Single(b => b.Label == "Tam kod").ValueChanged.InvokeAsync(designation));
        }

        /// <summary>Presses the Kaydet of the window in front.</summary>
        public Task SaveAsync() => Screen.ClickAsync("Kaydet", first: false);

        /// <summary>What the open windows say.</summary>
        public Task<string> WindowsAsync() => Screen.HtmlAsync(windows!.Value);

        public IReadOnlyList<string> Said() => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
