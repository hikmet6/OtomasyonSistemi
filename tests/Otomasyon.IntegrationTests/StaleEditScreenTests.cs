using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Bins;
using Otomasyon.Web.Ui.Pages.Branches;
using Otomasyon.Web.Ui.Pages.Catalog;
using Otomasyon.Web.Ui.Pages.Equivalence;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Parties;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Every edit window sends the version it was opened with; when it is refused it keeps what was typed and says why, and the
/// page reads its list again when the window is left, so the next window opens what is stored now.
/// </summary>
public sealed class StaleEditScreenTests
{
    private const string Refusal = "Kayıt siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private static readonly byte[] Opened = [1, 2, 3, 4, 5, 6, 7, 8];

    private static readonly CategorySummary Bearings =
        new(Guid.NewGuid(), null, "Rulman", "RLM", false, null, EquivalenceMode.Automatic, [], RowVersion: Opened);

    [Fact]
    public Task The_party_window() => AssertSendsOpenedAsync<PartyFormDialog, IPartiesClient, PartySummary, SavePartyRequest>(
        nameof(IPartiesClient.UpdateAsync), nameof(PartyFormDialog.Party),
        new(Guid.NewGuid(), "C-000001", "Eski", PartyKind.Company, null, null, null, null, null, true, false, true, DateTimeOffset.UnixEpoch, null, Opened),
        "Unvan", r => (r.Title, r.RowVersion));

    [Fact]
    public Task The_brand_window() => AssertSendsOpenedAsync<BrandFormDialog, ICatalogClient, BrandSummary, SaveBrandRequest>(
        nameof(ICatalogClient.UpdateBrandAsync), nameof(BrandFormDialog.Brand), new(Guid.NewGuid(), "Eski", true, Opened), "Ad", r => (r.Name, r.RowVersion));

    [Fact]
    public Task The_unit_window() => AssertSendsOpenedAsync<UnitFormDialog, ICatalogClient, UnitSummary, SaveUnitRequest>(
        nameof(ICatalogClient.UpdateUnitAsync), nameof(UnitFormDialog.Unit), new(Guid.NewGuid(), "Eski", "ad", false, Opened), "Ad", r => (r.Name, r.RowVersion));

    [Fact]
    public Task The_category_window() => AssertSendsOpenedAsync<CategoryFormDialog, ICatalogClient, CategorySummary, SaveCategoryRequest>(
        nameof(ICatalogClient.UpdateCategoryAsync), nameof(CategoryFormDialog.Category), Bearings, "Ad", r => (r.Name, r.RowVersion),
        name => name == nameof(ICatalogClient.SearchBaseCodesAsync) ? ApiResult<IReadOnlyList<BaseCodeSummary>>.Success([]) : null);

    [Fact]
    public Task The_base_code_window() => AssertSendsOpenedAsync<BaseCodeFormDialog, ICatalogClient, BaseCodeSummary, SaveBaseCodeRequest>(
        nameof(ICatalogClient.UpdateBaseCodeAsync), nameof(BaseCodeFormDialog.BaseCode), new(Guid.NewGuid(), "6204", "6204", Bearings.Id, [], RowVersion: Opened),
        "Ana kod", r => (r.Code, r.RowVersion), more: new() { [nameof(BaseCodeFormDialog.Categories)] = new[] { Bearings } });

    [Fact]
    public Task The_location_window() => AssertSendsOpenedAsync<BranchFormDialog, IOrganizationClient, BranchInfo, UpdateBranchRequest>(
        nameof(IOrganizationClient.UpdateBranchAsync), nameof(BranchFormDialog.Branch), new(Guid.NewGuid(), "DEPO", "Eski", BranchType.Warehouse, [], false, Opened),
        "Ad", r => (r.Name, r.RowVersion));

    [Fact]
    public Task The_shelf_window() => AssertSendsOpenedAsync<BinFormDialog, IInventoryClient, BinInfo, UpdateBinRequest>(
        nameof(IInventoryClient.UpdateBinAsync), nameof(BinFormDialog.Bin), Shelf(Opened), "Not (isteğe bağlı)", r => (r.Note!, r.RowVersion));

    [Fact]
    public Task The_storage_condition_window() => AssertSendsOpenedAsync<StorageConditionFormDialog, IInventoryClient, StorageConditionInfo, SaveStorageConditionRequest>(
        nameof(IInventoryClient.UpdateStorageConditionAsync), nameof(StorageConditionFormDialog.Condition), new(Guid.NewGuid(), "Eski", 5, false, false, true, Opened),
        "Ad", r => (r.Name, r.RowVersion));

    [Fact]
    public Task The_reason_window() => AssertSendsOpenedAsync<ReasonFormDialog, IStockOperationsClient, StockReasonInfo, SaveStockReasonRequest>(
        nameof(IStockOperationsClient.UpdateReasonAsync), nameof(ReasonFormDialog.Reason), new(Guid.NewGuid(), "Eski", StockReasonScope.Waste, false, 1, true, Opened),
        "Ad", r => (r.Name, r.RowVersion));

    [Fact]
    public Task The_card_exception_window() => AssertSendsOpenedAsync<OverrideFormDialog, IEquivalenceClient, EquivalenceOverrideSummary, SaveEquivalenceOverrideRequest>(
        nameof(IEquivalenceClient.UpdateOverrideAsync), nameof(OverrideFormDialog.Override), Exception(Opened), "Not", r => (r.Note!, r.RowVersion));

    [Fact]
    public Task The_base_code_pair_window() => AssertSendsOpenedAsync<BaseCodeAliasFormDialog, IEquivalenceClient, BaseCodeAliasSummary, SaveBaseCodeAliasRequest>(
        nameof(IEquivalenceClient.UpdateBaseAliasAsync), nameof(BaseCodeAliasFormDialog.Alias), Pair(Opened), "Not", r => (r.Note!, r.RowVersion),
        more: new() { [nameof(BaseCodeAliasFormDialog.Categories)] = new[] { Bearings } });

    [Fact]
    public Task The_base_code_rule_window() => AssertSendsOpenedAsync<BaseCodeAliasFormDialog, IEquivalenceClient, BaseCodeRuleSummary, SaveBaseCodeRuleRequest>(
        nameof(IEquivalenceClient.UpdateBaseRuleAsync), nameof(BaseCodeAliasFormDialog.Rule), Rule(Opened), "Not", r => (r.Note!, r.RowVersion),
        more: new() { [nameof(BaseCodeAliasFormDialog.Categories)] = new[] { Bearings }, [nameof(BaseCodeAliasFormDialog.IsRule)] = true });

    [Fact]
    public Task The_card_exceptions_page() => AssertReadsAgainAsync<OverridesPage, IEquivalenceClient, EquivalenceOverrideSummary>(
        CatalogPermissions.EquivalenceExceptionsManage, nameof(OverrideFormDialog.Override), o => o.RowVersion,
        (name, version) => name == nameof(IEquivalenceClient.GetOverridesAsync) ? List(Exception(version())) : null);

    [Fact]
    public Task The_base_code_pairs_page() => AssertReadsAgainAsync<BaseCodePairsPage, IEquivalenceClient, BaseCodeAliasSummary>(
        CatalogPermissions.EquivalenceManage, nameof(BaseCodeAliasFormDialog.Alias), a => a.RowVersion,
        (name, version) => name switch
        {
            nameof(IEquivalenceClient.GetBaseAliasesAsync) => List(Pair(version())),
            nameof(IEquivalenceClient.GetBaseRulesAsync) => List(Rule(Opened)),
            _ => Status(name),
        });

    private static readonly EquivalentProduct Card = new(Guid.NewGuid(), "RLM-1", "6205", Guid.NewGuid(), "6205", true);

    private static EquivalenceOverrideSummary Exception(byte[] version) => new(Guid.NewGuid(), Card, Card, EquivalenceOverrideKind.Equivalent, "Eski", version);

    private static BaseCodeAliasSummary Pair(byte[] version) => new(Guid.NewGuid(), Bearings.Id, "Rulman", "6806", "61806", BaseCodeAliasKind.Full, "Eski", version);

    private static BaseCodeRuleSummary Rule(byte[] version) => new(Guid.NewGuid(), Bearings.Id, "Rulman", "68##", "618##", "Eski", version);

    [Fact]
    public Task The_brands_page() => AssertReadsAgainAsync<BrandsPage, ICatalogClient, BrandSummary>(
        CatalogPermissions.DefinitionsManage, nameof(BrandFormDialog.Brand), b => b.RowVersion,
        (name, version) => name == nameof(ICatalogClient.GetBrandsAsync) ? List(new BrandSummary(Guid.NewGuid(), "SKF", true, version())) : null);

    [Fact]
    public Task The_units_page() => AssertReadsAgainAsync<UnitsPage, ICatalogClient, UnitSummary>(
        CatalogPermissions.DefinitionsManage, nameof(UnitFormDialog.Unit), u => u.RowVersion,
        (name, version) => name == nameof(ICatalogClient.GetUnitsAsync) ? List(new UnitSummary(Guid.NewGuid(), "Adet", "ad", false, version())) : null);

    [Fact]
    public Task The_categories_page() => AssertReadsAgainAsync<CategoriesPage, ICatalogClient, CategorySummary>(
        CatalogPermissions.DefinitionsManage, nameof(CategoryFormDialog.Category), c => c.RowVersion,
        (name, version) => name == nameof(ICatalogClient.GetCategoriesAsync) ? List(Bearings with { RowVersion = version() }) : null);

    [Fact]
    public Task The_base_codes_page() => AssertReadsAgainAsync<BaseCodesPage, ICatalogClient, BaseCodeSummary>(
        CatalogPermissions.ProductsManage, nameof(BaseCodeFormDialog.BaseCode), b => b.RowVersion,
        (name, version) => name switch
        {
            nameof(ICatalogClient.GetCategoriesAsync) => List(Bearings),
            nameof(ICatalogClient.SearchBaseCodesAsync) => List(new BaseCodeSummary(Guid.NewGuid(), "6204", "6204", Bearings.Id, [], RowVersion: version())),
            _ => null,
        });

    [Fact]
    public Task The_locations_page() => AssertReadsAgainAsync<BranchesPage, IOrganizationClient, BranchInfo>(
        OrganizationPermissions.BranchesManage, nameof(BranchFormDialog.Branch), b => b.RowVersion,
        (name, version) => name == nameof(IOrganizationClient.GetBranchesAsync) ? List(new BranchInfo(Guid.NewGuid(), "DEPO", "Depo", BranchType.Warehouse, [], false, version())) : null);

    [Fact]
    public Task The_storage_conditions_page() => AssertReadsAgainAsync<StorageConditionsPage, IInventoryClient, StorageConditionInfo>(
        InventoryPermissions.StorageConditionsManage, nameof(StorageConditionFormDialog.Condition), c => c.RowVersion,
        (name, version) => name == nameof(IInventoryClient.GetStorageConditionsAsync) ? List(new StorageConditionInfo(Guid.NewGuid(), "Kutulu", 1, true, false, true, version())) : null);

    [Fact]
    public Task The_reasons_page() => AssertReadsAgainAsync<ReasonsPage, IStockOperationsClient, StockReasonInfo>(
        InventoryPermissions.ReasonsManage, nameof(ReasonFormDialog.Reason), r => r.RowVersion,
        (name, version) => name == nameof(IStockOperationsClient.GetReasonsAsync) ? List(new StockReasonInfo(Guid.NewGuid(), "Kırık", StockReasonScope.Waste, false, 1, true, version())) : null);

    [Fact]
    public Task The_shelves_page() => AssertReadsAgainAsync<BinsPage, IInventoryClient, BinInfo>(
        InventoryPermissions.BinsManage, nameof(BinFormDialog.Bin), b => b.RowVersion, Shelves);

    [Fact]
    public Task The_products_page() => AssertReadsAgainAsync<ProductsPage, ICatalogClient, ProductSummary>(
        CatalogPermissions.ProductsManage, nameof(ProductFormDialog.Product), p => p.RowVersion,
        (name, version) => name switch
        {
            nameof(ICatalogClient.GetCategoriesAsync) => List(Bearings),
            nameof(ICatalogClient.GetBrandsAsync) => List(new BrandSummary(Guid.NewGuid(), "SKF", true)),
            nameof(ICatalogClient.GetUnitsAsync) => List(new UnitSummary(Guid.NewGuid(), "Adet", "ad")),
            nameof(ICatalogClient.SearchProductsAsync) => List(new ProductSummary(
                Guid.NewGuid(), "RLM-1", Bearings.Id, null, Guid.NewGuid(), "6205", "6205", "6205", Guid.NewGuid(), TrackingType.None, null, null, null, null, true,
                [], [], [], [], DateTimeOffset.UnixEpoch, null, version())),
            _ => null,
        }, "Kartı düzenle");

    [Fact]
    public Task The_belt_profiles_page() => AssertReadsAgainAsync<BeltProfilesPage, ICatalogClient, BeltProfileSummary>(
        CatalogPermissions.DefinitionsManage, nameof(BeltProfileFormDialog.Profile), p => p.RowVersion,
        (name, version) => name == nameof(ICatalogClient.GetBeltProfilesAsync)
            ? List(new BeltProfileSummary(Guid.NewGuid(), "SPA", "SPA", BeltKind.Timing, null, null, null, null, null, null, true, null, [], false, version()))
            : null);

    [Fact]
    public Task The_affixes_page() => AssertReadsAgainAsync<AffixDictionaryPage, IEquivalenceClient, AffixDefinitionSummary>(
        CatalogPermissions.EquivalenceManage, nameof(AffixFormDialog.Affix), a => a.RowVersion,
        (name, version) => name switch
        {
            nameof(IEquivalenceClient.SearchAffixesAsync) => List(new AffixDefinitionSummary(
                Guid.NewGuid(), "2RS", AffixPosition.Suffix, Bearings.Id, "Rulman", null, null, [], AffixEffect.Neutral, null, true, AffixSource.Manual, version())),
            nameof(IEquivalenceClient.GetClassesAsync) => List(new EquivalenceClassInfo("KAPAK", 1)),
            _ => Status(name),
        });

    [Fact]
    public Task The_groups_page() => AssertReadsAgainAsync<GroupsPage, IEquivalenceClient, EquivalenceGroupSummary>(
        CatalogPermissions.EquivalenceExceptionsManage, nameof(GroupFormDialog.Group), g => g.RowVersion, Groups);

    /// <summary>The members' window is another one of the same row: refused, it opens again with what is stored now too.</summary>
    [Fact]
    public Task The_groups_page_after_the_members() => AssertReadsAgainAsync<GroupsPage, IEquivalenceClient, EquivalenceGroupSummary>(
        CatalogPermissions.EquivalenceExceptionsManage, nameof(GroupMembersDialog.Group), g => g.RowVersion, Groups, "Kartlar");

    private static object? Groups(string name, Func<byte[]> version) =>
        name == nameof(IEquivalenceClient.GetGroupsAsync) ? List(new EquivalenceGroupSummary(Guid.NewGuid(), "Gres", null, 1, version())) : null;

    private static object? Status(string name) =>
        name == nameof(IEquivalenceClient.GetStatusAsync) ? ApiResult<EquivalenceStatus>.Success(new EquivalenceStatus(1, 0, 0)) : null;

    /// <summary>A shelf that could not be deleted because it changed is shown as it is now, so the next try is about that one.</summary>
    [Fact]
    public async Task The_shelf_that_is_not_deleted()
    {
        var reads = 0;
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.BinsView, InventoryPermissions.BinsManage], services =>
        {
            AddPage(services);
            services.AddSingleton(Fake.Of<IDialogService>((_, _) => Task.FromResult<object>(true)));
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult(name == nameof(IInventoryClient.DeleteBinAsync)
                ? ApiResult.Failed([Refusal])
                : Shelves(name, () => [(byte)++reads])!)));
        });
        await screen.ShowAsync<BinsPage>([]);

        await PressAsync(screen, "Sil");

        Assert.Equal(2, reads);
        Assert.Contains(screen.Service<ISnackbar>().ShownSnackbars, s => s.Message == Refusal);
    }

    /// <summary>"Pasife al" on the row saves the whole shelf too: with the version of the row pressed, and refused it reads the list again.</summary>
    [Fact]
    public async Task The_shelf_row_that_is_made_inactive()
    {
        var reads = 0;
        List<byte[]?> sent = [];
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.BinsView, InventoryPermissions.BinsManage], services =>
        {
            AddPage(services);
            services.AddSingleton(Fake.Of<IInventoryClient>((name, args) =>
            {
                if (name != nameof(IInventoryClient.UpdateBinAsync))
                {
                    return Task.FromResult(Shelves(name, () => [(byte)++reads])!);
                }

                sent.Add(((UpdateBinRequest)args[1]!).RowVersion);
                return Task.FromResult<object>(ApiResult<BinInfo>.Failed([Refusal]));
            }));
        });
        await screen.ShowAsync<BinsPage>([]);

        await PressAsync(screen, "Pasife al");
        await PressAsync(screen, "Pasife al");

        Assert.Equal([[1], [2]], sent);
        Assert.Contains(screen.Service<ISnackbar>().ShownSnackbars, s => s.Message == Refusal);
    }

    private static object? Shelves(string name, Func<byte[]> version) => name switch
    {
        nameof(IInventoryClient.GetBinBranchesAsync) => List(new BinBranchSummary(Depot, "DEPO", "Depo", true, 1, 1)),
        nameof(IInventoryClient.GetBinsAsync) => List(Shelf(version())),
        _ => null,
    };

    private static readonly Guid Depot = Guid.NewGuid();

    private static BinInfo Shelf(byte[] version) => new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA01", "Eski", true, true, RowVersion: version);

    private static object List<T>(T item) => ApiResult<IReadOnlyList<T>>.Success([item]);

    /// <summary>Opens the window with the record, types, saves twice: both saves carry the version opened and the text typed.</summary>
    private static async Task AssertSendsOpenedAsync<TDialog, TClient, TRecord, TRequest>(
        string save, string parameter, TRecord record, string box, Func<TRequest, (string Typed, byte[]? Version)> read,
        Func<string, object?>? others = null, DialogParameters? more = null)
        where TDialog : IComponent
        where TClient : class
    {
        List<(string Typed, byte[]? Version)> sent = [];
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            // The dialog's own client last: it takes the place of this one.
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<TClient>((name, args) =>
            {
                if (name == save)
                {
                    sent.Add(read((TRequest)args[1]!));
                    return Task.FromResult<object>(ApiResult<TRecord>.Failed([Refusal]));
                }

                return Task.FromResult(others?.Invoke(name) ?? throw new NotSupportedException(name));
            }));
        });
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        var parameters = more ?? [];
        parameters.Add(parameter, record);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<TDialog>("Düzenle", parameters));

        await screen.TypeAsync(box, "Yazdığım");
        await screen.ClickAsync("Kaydet");
        Assert.Contains(Refusal, await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.ClickAsync("Kaydet");

        Assert.Equal([("Yazdığım", Opened), ("Yazdığım", Opened)], sent);
    }

    /// <summary>
    /// "Düzenle", "Vazgeç", "Düzenle": the second window gets the version read after the first was left. A list that cannot be
    /// read again stays as it was and the page says so.
    /// </summary>
    private static async Task AssertReadsAgainAsync<TPage, TClient, TRecord>(
        string permission, string parameter, Func<TRecord, byte[]?> versionOf, Func<string, Func<byte[]>, object?> answer, string button = "Düzenle")
        where TPage : IComponent
        where TClient : class
    {
        var reads = 0;
        var lost = false;
        List<byte[]?> opened = [];
        await using var screen = ComponentRenderer.CreateFor([permission], services =>
        {
            // The page's own client last: it takes the place of this one.
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => Task.FromResult(
                name == nameof(ICatalogClient.GetBrandsAsync) ? List(new BrandSummary(Guid.NewGuid(), "SKF", true)) : List(Bearings))));
            services.AddSingleton(Fake.Of<TClient>((name, _) =>
            {
                var given = answer(name, () => [(byte)++reads]) ?? throw new NotSupportedException(name);
                return Task.FromResult(lost ? Lost(given) : given);
            }));
            AddPage(services);
            services.AddSingleton(Fake.Of<IDialogService>((_, args) =>
            {
                opened.Add(versionOf((TRecord)args.OfType<DialogParameters>().Single().Get<object>(parameter)!));
                return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Cancel())));
            }));
        });
        var page = await screen.ShowAsync<TPage>([]);

        await PressAsync(screen, button);
        await PressAsync(screen, button);

        Assert.Equal([[1], [2]], opened);

        lost = true;
        await PressAsync(screen, button);
        Assert.Contains($"Liste yeniden okunamadı; önceki hali gösteriliyor. {Unreached}", await screen.HtmlAsync(page), StringComparison.Ordinal);
        lost = false;
        await PressAsync(screen, button);
        Assert.Equal([[1], [2], [3], [3]], opened);
        Assert.DoesNotContain("Liste yeniden okunamadı", await screen.HtmlAsync(page), StringComparison.Ordinal);
    }

    private const string Unreached = "Sunucuya ulaşılamadı.";

    /// <summary>The same answer, but it never came.</summary>
    private static object Lost(object given) =>
        given.GetType().GetMethod(nameof(ApiResult.Failed), [typeof(IEnumerable<string>)])!.Invoke(null, [new[] { Unreached }])!;

    /// <summary>What a page needs around it: a computer's width (a phone's list has no edit buttons) and the Excel button's services, never used here.</summary>
    private static void AddPage(IServiceCollection services)
    {
        services.AddCascadingValue(_ => Breakpoint.Lg);
        services.AddSingleton<NavigationManager, StayingNavigation>();
        services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(System.Reflection.DispatchProxy.Create<IFileDownloader, FieldMessageTests.NoCalls>());
    }

    private static Task PressAsync(ComponentRenderer screen, string title) => screen.RunAsync(() =>
        screen.Parts<MudIconButton>().First(b => title.Equals(b.UserAttributes.GetValueOrDefault("title"))).OnClick.InvokeAsync(new()));

    /// <summary>The shelves page writes its location into the address; there is none here to write into.</summary>
    private sealed class StayingNavigation : NavigationManager
    {
        public StayingNavigation() => Initialize("https://localhost/", "https://localhost/");

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
        }
    }
}
