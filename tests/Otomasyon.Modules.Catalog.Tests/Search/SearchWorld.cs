using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Catalog.Tests.Equivalence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Search;

/// <summary>
/// A search index built in memory from full codes read with the shipped dictionary, as the loader would read the cards,
/// and a stock answer the test sets (the fake <see cref="IStockAvailability"/>).
/// </summary>
internal sealed class SearchWorld : IStockAvailability, ISearchIndexReader
{
    public static readonly Guid Unit = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    public static readonly Guid Depo1 = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
    public static readonly Guid Magaza = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    private readonly EquivalenceDictionary words;

    private readonly Dictionary<Guid, ProductStockLevels> stock = [];
    private readonly Dictionary<Guid, string> groups = [];
    private readonly Dictionary<Guid, Guid> members = [];
    private readonly List<OverrideRow> overrides = [];
    private long ticket;
    private int number;

    public SearchWorld(EquivalenceDictionary? dictionary = null)
    {
        words = dictionary ?? SeedDictionary.Seeded;
        Data = new SearchIndexData(words);
        var names = new Dictionary<Guid, string>
        {
            [Rulman] = "Rulman", [SabitBilyali] = "Sabit Bilyalı", [EgikBilyali] = "Eğik Bilyalı", [SilindirikMakarali] = "Silindirik Makaralı",
            [KonikMakarali] = "Konik Makaralı", [OynakMakarali] = "Oynak Makaralı", [Eksenel] = "Eksenel", [Kayis] = "V Kayış", [Gres] = "Gres",
            [Lineer] = "Lineer", [SeedDictionary.OynakBilyali] = "Oynak Bilyalı", [SeedDictionary.Igneli] = "İğneli",
            [SeedDictionary.YatakliRulman] = "Yataklı Rulman", [SeedDictionary.Aksesuar] = "Rulman Aksesuar",
        };
        var categories = names.ToDictionary(
            n => n.Key,
            n => new CategoryInfo(
                n.Key,
                words.Category(n.Key)?.ParentId,
                n.Value,
                n.Key == Gres ? EquivalenceMode.Manual : EquivalenceMode.Automatic,
                n.Key == Kayis ? CodeScheme.Belt : CodeScheme.Standard));
        Data.SetReference(
            categories,
            SeedDictionary.AllBrands.ToDictionary(b => b.Key, b => new BrandInfo(b.Key, b.Value, true)),
            new Dictionary<Guid, string> { [Unit] = "Adet" });
        Data.SetDefinitions(words, [], groups);
    }

    public SearchIndexData Data { get; }

    /// <summary>A card as the product writer and the index loader would keep it.</summary>
    public CardRow Card(
        string designation, Guid category, Guid brand, bool active = true, string? name = null, Guid? baseCodeId = null,
        IReadOnlyList<string>? altCodes = null, IReadOnlyList<string>? barcodes = null)
    {
        var parse = DesignationParser.Parse(designation, category, brand, words);
        var status = ProductEquivalence.StatusFor(parse, baseCodeId is not null);
        var key = status == ParseStatus.Parsed ? parse.Key : null;
        var (classes, tentative) = SearchIndexLoader.Read(designation, category, brand, status, key, words);
        var row = new CardRow(
            Guid.NewGuid(),
            $"RLM-{++number:000000}",
            designation,
            CodeNormalizer.Normalize(designation),
            name ?? designation,
            SearchText.Fold(name ?? designation),
            brand,
            category,
            parse.RootCategoryId,
            baseCodeId,
            parse.BaseCodeDerivable ? parse.CanonicalBase : null,
            key,
            classes,
            status,
            null,
            active,
            [.. barcodes ?? []],
            [.. (altCodes ?? []).Select(a => new CardAltCode(a, CodeNormalizer.Normalize(a), AltCodeKind.Supplier))],
            Unit,
            100m,
            "TRY",
            tentative,
            1,
            null)
        {
            ReadWith = words,
        };
        Data.Upsert(row, ++ticket);
        return row;
    }

    public BaseRow Base(string code, Guid category, decimal bore, decimal outer, decimal? width)
    {
        var row = new BaseRow(Guid.NewGuid(), category, code, CodeNormalizer.Normalize(code), bore, outer, width, null, null);
        Data.SetBase(row);
        return row;
    }

    public void Group(string name, params CardRow[] cards)
    {
        var id = Guid.NewGuid();
        groups[id] = name;
        foreach (var card in cards)
        {
            members[card.Id] = id;
        }

        Data.SetDefinitions(words, overrides, groups);
        Data.SetGroups(members);
    }

    public void Override(CardRow a, CardRow b, EquivalenceOverrideKind kind)
    {
        overrides.Add(new OverrideRow(a.Id, b.Id, kind));
        Data.SetDefinitions(words, overrides, groups);
        Data.SetGroups(members);
    }

    /// <summary>Available stock of a card at a location.</summary>
    public void Stock(CardRow card, Guid branch, decimal available, decimal incoming = 0)
    {
        var levels = stock.GetValueOrDefault(card.Id)?.Branches.ToList() ?? [];
        levels.Add(new BranchStockLevels(branch, available, incoming, 0, 0, 0, 0, []));
        stock[card.Id] = new ProductStockLevels(card.Id, levels);
    }

    public int StockCalls { get; private set; }

    public Task<SearchResponse> SearchAsync(SearchRequest request, bool stockVisible = true, bool priceVisible = true) =>
        SearchEngine.SearchAsync(request, new SearchViewer(stockVisible, priceVisible), this, this, TestContext.Current.CancellationToken);

    public T Read<T>(Func<SearchIndexData, T> read) => read(Data);

    public Task<SearchResponse> SearchAsync(string query, Guid? branch = null, bool stockVisible = true) =>
        SearchAsync(new SearchRequest(query, branch), stockVisible);

    /// <summary>The ids of the last <see cref="GetAsync"/> call.</summary>
    public IReadOnlyCollection<Guid> LastStockIds { get; private set; } = [];

    public Task<IReadOnlyDictionary<Guid, ProductStockLevels>> GetAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        StockCalls++;
        LastStockIds = productIds;
        IReadOnlyDictionary<Guid, ProductStockLevels> answer = productIds.Where(stock.ContainsKey).ToDictionary(id => id, id => stock[id]);
        return Task.FromResult(answer);
    }

    public Task<StockedProducts> GetStockedAsync(Guid? branchId, CancellationToken cancellationToken = default)
    {
        StockCalls++;
        var anywhere = stock.Where(s => s.Value.Branches.Any(b => b.Available > 0)).Select(s => s.Key).ToHashSet();
        var here = stock.Where(s => s.Value.Branches.Any(b => b.BranchId == branchId && b.Available > 0)).Select(s => s.Key).ToHashSet();
        return Task.FromResult(new StockedProducts(here, anywhere));
    }
}

/// <summary>Reads an answer by layer as full codes.</summary>
internal static class SearchAnswer
{
    public static SearchLayerResult Layer(this SearchGroup group, SearchLayer layer) => group.Layers.Single(l => l.Layer == layer);

    public static IReadOnlyList<string> Codes(this SearchGroup group, SearchLayer layer) => [.. group.Layer(layer).Cards.Select(c => c.Designation)];

    public static SearchGroup Only(this SearchResponse response) => Assert.Single(response.Groups, g => g.Reading is not null);
}
