using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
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
using Otomasyon.Web.Ui.Pages.Catalog;
using Otomasyon.Web.Ui.Pages.Equivalence;
using Otomasyon.Web.Ui.Pages.Parties;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>The screens whose list the server may cut: they say so, and what is typed into their search goes to the server.</summary>
public sealed class ListCutScreenTests
{
    private const string Shown = "gösteriliyor;";

    private static readonly Guid Category = Guid.NewGuid();
    private static readonly Guid Depot = Guid.NewGuid();

    /// <summary>Cariler asks for the list and not for the few suggestions of the boxes, also with a search.</summary>
    [Theory]
    [InlineData(PartyLists.Parties, true)]
    [InlineData(PartyLists.Parties - 1, false)]
    public async Task The_party_list_says_when_it_is_cut(int rows, bool cut)
    {
        List<string?> asked = [];
        await using var screen = CreateFor([PartiesPermissions.PartiesView], services =>
            services.AddSingleton(Fake.Of<IPartiesClient>((name, args) =>
            {
                Assert.Equal(nameof(IPartiesClient.ListAsync), name);
                asked.Add((string?)args[0]);
                return Of<IReadOnlyList<PartyListItem>>([.. Enumerable.Range(1, rows).Select(n =>
                    new PartyListItem(Guid.NewGuid(), $"C-{n:D6}", $"Cari {n}", PartyKind.Company, true, false, true))]);
            })));
        var page = await screen.ShowAsync<PartiesPage>([]);

        Assert.Equal(cut, (await screen.HtmlAsync(page)).Contains("İlk 500 cari gösteriliyor; aramayı daraltın.", StringComparison.Ordinal));

        await SearchAsync(screen, "rulman");
        Assert.Equal([null, "rulman"], asked);
        Assert.Equal(cut, (await screen.HtmlAsync(page)).Contains(Shown, StringComparison.Ordinal));
    }

    /// <summary>Every list of the catalog's definitions that the server cuts.</summary>
    [Theory]
    [InlineData(typeof(BaseCodesPage), "İlk 500 ana kod gösteriliyor; aramayı daraltın.")]
    [InlineData(typeof(ProductsPage), "İlk 200 kart gösteriliyor; aramayı daraltın.")]
    [InlineData(typeof(AffixDictionaryPage), "İlk 500 kayıt gösteriliyor; süzgeçleri daraltın.")]
    [InlineData(typeof(UndefinedAffixesPage), "İlk 500 ek gösteriliyor; aramayı daraltın.")]
    [InlineData(typeof(GroupsPage), "İlk 500 grup gösteriliyor; aramayı daraltın.")]
    [InlineData(typeof(ClassRelationsPage), "İlk 500 ilişki gösteriliyor; sınıfa göre süzün.")]
    [InlineData(typeof(OverridesPage), "İlk 500 istisna gösteriliyor; karta göre süzün.")]
    [InlineData(typeof(BaseCodePairsPage), "İlk 500 eş gösteriliyor; aramayı daraltın.")]
    public async Task A_definition_list_says_when_it_is_cut(Type page, string text)
    {
        foreach (var full in new[] { true, false })
        {
            await using var screen = Definitions(full ? 0 : 1);
            var root = await (Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent>)typeof(ComponentRenderer)
                .GetMethod(nameof(ComponentRenderer.ShowAsync))!.MakeGenericMethod(page).Invoke(screen, [new Dictionary<string, object?>()])!;
            var html = await screen.HtmlAsync(root);

            Assert.Equal(full, html.Contains(text, StringComparison.Ordinal));
            Assert.Equal(full, html.Contains(Shown, StringComparison.Ordinal));
        }
    }

    /// <summary>Ana Kod Eşleri has one search for the pairs and the rules, within the category chosen.</summary>
    [Fact]
    public async Task The_pairs_and_the_rules_are_searched_on_the_server()
    {
        List<(string List, string? Query)> asked = [];
        await using var screen = CreateFor([CatalogPermissions.EquivalenceView], services =>
        {
            services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => Of<IReadOnlyList<CategorySummary>>([])));
            services.AddSingleton(Fake.Of<IEquivalenceClient>((name, args) =>
            {
                switch (name)
                {
                    case nameof(IEquivalenceClient.GetBaseAliasesAsync):
                        asked.Add(("pairs", (string?)args[1]));
                        return Of<IReadOnlyList<BaseCodeAliasSummary>>([]);
                    case nameof(IEquivalenceClient.GetBaseRulesAsync):
                        asked.Add(("rules", (string?)args[1]));
                        return Of<IReadOnlyList<BaseCodeRuleSummary>>([]);
                    default:
                        return Task.FromResult<object>(ApiResult<EquivalenceStatus>.Failed(["okunamadı"]));
                }
            }));
        });
        var page = await screen.ShowAsync<BaseCodePairsPage>([]);
        asked.Clear();
        await SearchAsync(screen, " 6806 ");

        Assert.Equal([("pairs", "6806"), ("rules", "6806")], asked);
        Assert.Contains("Aramaya uyan eş yok.", await screen.HtmlAsync(page), StringComparison.Ordinal);
    }

    /// <summary>Typing asks again and again: the answer about the text before does not replace the later one.</summary>
    [Fact]
    public async Task The_slower_answer_of_an_older_group_search_is_dropped()
    {
        var slow = new TaskCompletionSource();
        await using var screen = CreateFor([CatalogPermissions.EquivalenceView], services =>
            services.AddSingleton(Fake.Of<IEquivalenceClient>(async (_, args) =>
            {
                if (args[0] is "ka")
                {
                    await slow.Task;
                }

                return ApiResult<IReadOnlyList<EquivalenceGroupSummary>>.Success([new(Guid.NewGuid(), $"Grup {args[0]}", null, 1, [1])]);
            })));
        var page = await screen.ShowAsync<GroupsPage>([]);

        var older = SearchAsync(screen, "ka");
        await SearchAsync(screen, "kapak");
        slow.SetResult();
        await older;

        var html = await screen.HtmlAsync(page);
        Assert.Equal((true, false), (html.Contains("Grup kapak", StringComparison.Ordinal), html.Contains("Grup ka<", StringComparison.Ordinal)));
    }

    /// <summary>A location with more bins than one list holds: the shelves are asked for under the filters of the screen, and the areas stay.</summary>
    [Fact]
    public async Task The_shelves_of_a_cut_list_are_searched_on_the_server()
    {
        var area = Bin(BinKind.Incoming, "GELENLER");
        var beyond = Bin(BinKind.Shelf, "ZZ99");
        List<(string? Query, bool? Active, string? Prefix)> asked = [];
        await using var screen = Shelves(
            [area, .. Enumerable.Range(1, BinLists.Bins - 1).Select(n => Bin(BinKind.Shelf, $"A{n:D4}"))],
            (query, active, prefix) =>
            {
                asked.Add((query, active, prefix));
                return query == "zz99" ? [beyond] : [.. Enumerable.Range(1, BinLists.Bins).Select(n => Bin(BinKind.Shelf, $"A{n:D4}"))];
            });
        var page = await screen.ShowAsync<BinsPage>([]);
        Assert.Contains("İlk 5.000 raf gösteriliyor; aramayı daraltın.", await screen.HtmlAsync(page), StringComparison.Ordinal);

        await SearchAsync(screen, "zz99");
        var html = await screen.HtmlAsync(page);
        Assert.Equal((true, true, false),
            (html.Contains("<b>ZZ99</b>", StringComparison.Ordinal), html.Contains("Gelenler", StringComparison.Ordinal), html.Contains(Shown, StringComparison.Ordinal)));

        await screen.RunAsync(() => screen.Parts<MudSwitch<bool>>().Single().ValueChanged.InvokeAsync(true));
        Assert.Equal([("", true, ""), ("zz99", true, ""), ("zz99", null, "")], asked);
    }

    /// <summary>A list that came whole is filtered on the screen, without a word about a cut and without asking again.</summary>
    [Fact]
    public async Task The_shelves_of_a_whole_list_are_filtered_on_the_screen()
    {
        await using var screen = Shelves([Bin(BinKind.Shelf, "AA01"), Bin(BinKind.Shelf, "ZZ99")], (_, _, _) => throw new InvalidOperationException("Not asked."));
        var page = await screen.ShowAsync<BinsPage>([]);
        await SearchAsync(screen, "zz");

        var html = await screen.HtmlAsync(page);
        Assert.Equal((true, false, false),
            (html.Contains("<b>ZZ99</b>", StringComparison.Ordinal), html.Contains("<b>AA01</b>", StringComparison.Ordinal), html.Contains(Shown, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("ı01")]
    [InlineData("İ01")]
    public async Task The_shelves_of_a_whole_list_are_found_with_a_turkish_i(string typed)
    {
        await using var screen = Shelves([Bin(BinKind.Shelf, "AA01"), Bin(BinKind.Shelf, "BI01")], (_, _, _) => throw new InvalidOperationException("Not asked."));
        var page = await screen.ShowAsync<BinsPage>([]);
        await SearchAsync(screen, typed);

        var html = await screen.HtmlAsync(page);
        Assert.Equal((true, false), (html.Contains("<b>BI01</b>", StringComparison.Ordinal), html.Contains("<b>AA01</b>", StringComparison.Ordinal)));
    }

    /// <summary>A shelf with more rows than one page: the forms offer them all, each once.</summary>
    [Fact]
    public async Task A_bin_is_read_whole()
    {
        var rows = Enumerable.Range(1, WholeBin.PageSize + 1)
            .Select(n => new BinContentRow(Guid.NewGuid(), $"RLM-{n}", $"{n}", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 1), Guid.NewGuid(), 1, default)).ToList();
        List<(int, int)> asked = [];
        var stock = Fake.Of<IStockClient>((_, args) =>
        {
            var (skip, take) = ((int)args[1]!, (int)args[2]!);
            asked.Add((skip, take));

            // Something was put into the bin after the first page: its last row comes again with the second.
            return Of(new BinContents(Bin(BinKind.Shelf, "AA01"), rows.Count, [.. rows.Skip(skip == 0 ? 0 : skip - 1).Take(take)]));
        });

        var whole = await stock.GetWholeBinAsync(Guid.NewGuid());

        Assert.Equal(rows, whole.Value!.Rows);
        Assert.Equal([(0, WholeBin.PageSize), (WholeBin.PageSize, WholeBin.PageSize)], asked);
    }

    /// <summary>A category with more base codes than one list holds: the card's own is shown, any other is found, and one that exists is not called new.</summary>
    [Fact]
    public async Task The_card_window_finds_a_base_code_past_the_end_of_the_list()
    {
        var (own, derived) = (Code("ZZ1"), Code("ZZ2"));
        List<SaveProductRequest> saved = [];
        var card = new ProductSummary(
            Guid.NewGuid(), "RLM-1", Category, own.Id, Guid.NewGuid(), "ZZ1", "ZZ1", "Rulman", Guid.NewGuid(), TrackingType.None, null, null, null, null, true, [], [], [], [], DateTimeOffset.UnixEpoch, null, [1]);
        await using var screen = CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<ICatalogClient>((name, args) =>
            {
                switch (name)
                {
                    case nameof(ICatalogClient.GetBaseCodeAsync):
                        return Of(own);
                    case nameof(ICatalogClient.SearchBaseCodesAsync):
                        return Of<IReadOnlyList<BaseCodeSummary>>(args[0] is "ZZ2" ? [derived]
                            : [.. Enumerable.Range(1, CatalogLists.BaseCodes).Select(n => Code($"A{n}"))]);
                    case nameof(ICatalogClient.UpdateProductAsync):
                        saved.Add((SaveProductRequest)args[1]!);
                        return Of(card);
                    default:
                        throw new NotSupportedException(name);
                }
            }));
            services.AddSingleton(Fake.Of<IEquivalenceClient>((name, _) => name == nameof(IEquivalenceClient.ParseAsync)
                ? Of(new DesignationPreview(ParseStatus.Parsed, "ZZ2", "ZZ2", "ZZ2", [], null, "ZZ2"))
                : Task.FromResult<object>(ApiResult<ProductEquivalents>.Failed(["okunamadı"]))));
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Of<IReadOnlyList<BranchInfo>>([])));
        });
        var window = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ProductFormDialog>("Kart", new DialogParameters
        {
            ["Product"] = card, ["CanSeeEquivalence"] = true, ["Categories"] = Array.Empty<CategorySummary>(),
            ["Brands"] = Array.Empty<BrandSummary>(), ["Units"] = Array.Empty<UnitSummary>(),
        }));
        MudAutocomplete<BaseCodeSummary> Box() => screen.Parts<MudAutocomplete<BaseCodeSummary>>().Single();

        Assert.Equal(own.Id, Box().GetState(b => b.Value)?.Id);
        var html = await screen.HtmlAsync(window);
        Assert.Contains("ZZ2 ana kodunu gösteriyor; seçilen ana kod ZZ1", html, StringComparison.Ordinal);

        await screen.RunAsync(() => Box().ValueChanged.InvokeAsync(null));
        html = await screen.HtmlAsync(window);
        Assert.DoesNotContain("ana kodu yok; kaydedince açılır", html, StringComparison.Ordinal);
        Assert.Contains("ZZ2 ana kodunun ölçüsü girilmemiş", html, StringComparison.Ordinal);

        var offered = await Box().SearchFunc!("ZZ2", TestContext.Current.CancellationToken)!;
        await screen.RunAsync(() => Box().ValueChanged.InvokeAsync(Assert.Single(offered!)));
        Assert.Equal(derived.Id, Box().GetState(b => b.Value)?.Id);

        await screen.ClickAsync("Kaydet");
        Assert.Equal(derived.Id, Assert.Single(saved).BaseCodeId);
    }

    /// <summary>A page with the Excel buttons the lists have, which these tests do not press.</summary>
    private static ComponentRenderer CreateFor(IEnumerable<string> permissions, Action<IServiceCollection> clients) => ComponentRenderer.CreateFor(permissions, services =>
    {
        services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
        services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
        clients(services);
    });

    private static Task SearchAsync(ComponentRenderer screen, string text) =>
        screen.RunAsync(() => screen.Parts<MudTextField<string>>().First(b => b.Label == "Ara" || b.Placeholder == "Raf kodunda ara").ValueChanged.InvokeAsync(text));

    private static Task<object> Of<T>(T value) => Task.FromResult<object>(ApiResult<T>.Success(value));

    private static BinInfo Bin(BinKind kind, string code) => new(Guid.NewGuid(), Depot, "DEPO", kind, code, null, true, true, false, false);

    private static BaseCodeSummary Code(string code) => new(Guid.NewGuid(), code, code, Category, []);

    private static ComponentRenderer Shelves(IReadOnlyList<BinInfo> whole, Func<string?, bool?, string?, IReadOnlyList<BinInfo>> search) =>
        CreateFor([InventoryPermissions.BinsView], services =>
        {
            services.AddSingleton<NavigationManager, StayingNavigation>();
            services.AddSingleton(Fake.Of<IInventoryClient>((name, args) => name switch
            {
                nameof(IInventoryClient.GetBinBranchesAsync) => Of<IReadOnlyList<BinBranchSummary>>([new(Depot, "DEPO", "Depo", true, 1, 1)]),
                nameof(IInventoryClient.GetBinsAsync) => Of(whole),
                nameof(IInventoryClient.SearchShelvesAsync) => Of(search((string?)args[1], (bool?)args[2], (string?)args[3])),
                _ => throw new NotSupportedException(name),
            }));
        });

    /// <summary>The definition screens with full lists, or with <paramref name="less"/> rows less.</summary>
    private static ComponentRenderer Definitions(int less) => CreateFor([CatalogPermissions.ProductsView, CatalogPermissions.EquivalenceView], services =>
    {
        var equivalence = Enumerable.Range(1, CatalogLists.Equivalence - less).ToList();
        var product = new EquivalentProduct(Guid.NewGuid(), "RLM-1", "6205", Guid.NewGuid(), "Rulman", true, null);
        services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => name switch
        {
            nameof(ICatalogClient.GetCategoriesAsync) => Of<IReadOnlyList<CategorySummary>>([]),
            nameof(ICatalogClient.GetBrandsAsync) => Of<IReadOnlyList<BrandSummary>>([]),
            nameof(ICatalogClient.GetUnitsAsync) => Of<IReadOnlyList<UnitSummary>>([]),
            nameof(ICatalogClient.SearchBaseCodesAsync) => Of<IReadOnlyList<BaseCodeSummary>>([.. Enumerable.Range(1, CatalogLists.BaseCodes - less).Select(n => Code($"A{n}"))]),
            nameof(ICatalogClient.SearchProductsAsync) => Of<IReadOnlyList<ProductSummary>>([.. Enumerable.Range(1, CatalogLists.Products - less).Select(n => new ProductSummary(
                Guid.NewGuid(), $"RLM-{n}", Category, null, Guid.NewGuid(), "6205", "6205", "Rulman", Guid.NewGuid(), TrackingType.None, null, null, null, null, true, [], [], [], [], DateTimeOffset.UnixEpoch, null, [1]))]),
            _ => throw new NotSupportedException(name),
        }));
        services.AddSingleton(Fake.Of<IEquivalenceClient>((name, _) => name switch
        {
            nameof(IEquivalenceClient.SearchAffixesAsync) => Of<IReadOnlyList<AffixDefinitionSummary>>([.. equivalence.Select(Affix)]),
            nameof(IEquivalenceClient.GetUndefinedAffixesAsync) => Of<IReadOnlyList<UndefinedAffix>>(
                [.. equivalence.Select(n => new UndefinedAffix($"X{n}", AffixPosition.Suffix, null, null, 1, [], [], null, null))]),
            nameof(IEquivalenceClient.GetGroupsAsync) => Of<IReadOnlyList<EquivalenceGroupSummary>>([.. equivalence.Select(n => new EquivalenceGroupSummary(Guid.NewGuid(), $"Grup {n}", null, 1, [1]))]),
            nameof(IEquivalenceClient.GetClassesAsync) => Of<IReadOnlyList<EquivalenceClassInfo>>([]),
            nameof(IEquivalenceClient.GetClassRelationsAsync) => Of<IReadOnlyList<ClassRelationSummary>>([.. equivalence.Select(n => new ClassRelationSummary(Guid.NewGuid(), $"A{n}", $"B{n}", null))]),
            nameof(IEquivalenceClient.GetOverridesAsync) => Of<IReadOnlyList<EquivalenceOverrideSummary>>(
                [.. equivalence.Select(_ => new EquivalenceOverrideSummary(Guid.NewGuid(), product, product, EquivalenceOverrideKind.Equivalent, null))]),
            nameof(IEquivalenceClient.GetBaseAliasesAsync) => Of<IReadOnlyList<BaseCodeAliasSummary>>(
                [.. equivalence.Select(n => new BaseCodeAliasSummary(Guid.NewGuid(), Category, "Rulman", $"A{n}", $"B{n}", BaseCodeAliasKind.Full, null))]),
            nameof(IEquivalenceClient.GetBaseRulesAsync) => Of<IReadOnlyList<BaseCodeRuleSummary>>([]),
            _ => Task.FromResult<object>(ApiResult<EquivalenceStatus>.Failed(["okunamadı"])),
        }));
    });

    private static AffixDefinitionSummary Affix(int n) => new(
        Guid.NewGuid(), $"X{n}", AffixPosition.Suffix, Category, "Rulman", null, null, [], AffixEffect.Neutral, null, true, AffixSource.Manual, [1]);

    /// <summary>The page writes its location into its address.</summary>
    private sealed class StayingNavigation : NavigationManager
    {
        public StayingNavigation() => Initialize("https://localhost/", "https://localhost/raflar");

        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).ToString();
    }
}
