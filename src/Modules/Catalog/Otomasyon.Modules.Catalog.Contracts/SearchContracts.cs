namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>What the search text turned out to be (issue 08).</summary>
public enum SearchKind
{
    /// <summary>Nothing to search: shorter than two characters, or no text and no filter.</summary>
    Empty = 0,

    /// <summary>A barcode, an internal code or an alternative code: <see cref="SearchResponse.Resolved"/> holds the cards.</summary>
    Identifier = 1,

    /// <summary>A full code read by the engine: groups of layers per reading.</summary>
    Designation = 2,

    /// <summary>A belt code (<c>SPC 5300 Lw</c>).</summary>
    Belt = 3,

    /// <summary>A size (<c>20x47x14</c>, <c>17x1350</c>): the size groups stand in for the text search.</summary>
    Size = 4,

    /// <summary>Only text matches (names, parts of codes, a brand alone).</summary>
    Text = 5,

    /// <summary>No text, only filters (sizes, category, brand).</summary>
    Filter = 6,
}

/// <summary>The layers of a reading (ADR 0002), then the text and size groups.</summary>
public enum SearchLayer
{
    /// <summary>Tam eşdeğer: the same key.</summary>
    Exact = 1,

    /// <summary>Koşullu eşdeğer: a key one or two class relations or conditional base code pairs away.</summary>
    Conditional = 2,

    /// <summary>Aynı ana kodda, yazdığınız eklerle: the same base code with more classes than written.</summary>
    SameBaseWithQuery = 3,

    /// <summary>Aynı ana kodun diğer varyantları.</summary>
    SameBaseOther = 4,

    /// <summary>Aynı ebatta, farklı ana kod (size roles d, D, B).</summary>
    SameSize = 5,

    /// <summary>Metin eşleşmeleri.</summary>
    Text = 6,

    /// <summary>Ölçüye uyanlar.</summary>
    Dimension = 7,

    /// <summary>Süzgece uyanlar: a category or a brand listed without text.</summary>
    Filter = 8,
}

/// <summary>Why a card is in the answer.</summary>
public enum SearchMatch
{
    Key = 1,
    Conditional = 2,
    Exception = 3,
    Group = 4,
    Barcode = 5,
    InternalCode = 6,
    AltCode = 7,
    Text = 8,

    /// <summary>The same base code (layers 3 and 4).</summary>
    BaseCode = 9,

    /// <summary>The same size (layer 5 and the size groups).</summary>
    Size = 10,
}

/// <summary>
/// A card's stock at one location as the search shows it, in its base unit (the shape of the stock module's levels:
/// <see cref="Available"/> is shelves plus Gelenler less <see cref="Allocated"/>, <see cref="Incoming"/> is what stands in
/// Gelenler, and <see cref="AvailableByCondition"/> splits the goods, allocated ones too). The contracts reference only the
/// shared kernel, so the shape is repeated here.
/// </summary>
public sealed record SearchBranchStock(
    Guid BranchId,
    decimal Available,
    decimal Incoming,
    decimal Reserved,
    decimal Outgoing,
    decimal InTransit,
    decimal Damaged,
    IReadOnlyList<SearchConditionQuantity> AvailableByCondition)
{
    /// <summary>What open customer orders hold of it at the location (Tahsisli, T2-03).</summary>
    public decimal Allocated { get; init; }
}

/// <summary>Goods on shelves and in Gelenler in one storage condition (Muhafaza durumu), in priority order.</summary>
public sealed record SearchConditionQuantity(Guid ConditionId, string Name, int Priority, decimal Quantity);

/// <summary>A card's stock at the locations the caller may see that hold any.</summary>
public sealed record SearchStock(IReadOnlyList<SearchBranchStock> Branches);

/// <summary>
/// One card of a search answer. <paramref name="ListPrice"/> and <paramref name="Currency"/> only for a caller with the price
/// permission; <paramref name="Stock"/> only for one with the stock permission. No cost and no party data, ever.
/// <paramref name="Tentative"/>: a Belirsiz card whose full code reads this way too ("Olası", S3). <paramref name="SameCode"/>:
/// its full code is the text written.
/// </summary>
public sealed record SearchCard(
    Guid Id,
    string InternalCode,
    string Designation,
    string Name,
    Guid BrandId,
    string BrandName,
    Guid CategoryId,
    string CategoryName,
    string? BaseCode,
    string UnitSymbol,
    bool IsActive,
    ParseStatus ParseStatus,
    IReadOnlyList<string> Classes,
    string? Reason,
    SearchMatch Match,
    bool Tentative,
    bool SameCode,
    decimal? ListPrice,
    string? Currency,
    SearchStock? Stock);

/// <summary>
/// One layer of a group: <paramref name="Total"/> candidates, a page of them. Paging reaches the first
/// <paramref name="Kept"/> (at most 1000; <paramref name="Truncated"/> when there are more), stock first, so a card in stock
/// is never out of reach while the layer holds at most 1000 of them.
/// </summary>
public sealed record SearchLayerResult(SearchLayer Layer, int Total, bool Truncated, IReadOnlyList<SearchCard> Cards, int Kept);

/// <summary>
/// A reading of the text (Okuma). <paramref name="Label"/> is set when the text reads more than one way (<c>608 · 2RS</c>,
/// <c>Lw 1350</c>, <c>Rulman 22 × 5300</c>). <paramref name="Keys"/> lists every key when a token being typed was completed.
/// </summary>
public sealed record SearchReading(
    string? Label,
    string? BaseCode,
    string? CanonicalBase,
    string? Key,
    IReadOnlyList<string> Classes,
    ParseStatus Status,
    string? CategoryName,
    IReadOnlyList<string>? Keys = null);

/// <summary>A reading with its layers; a text or size group has no reading.</summary>
public sealed record SearchGroup(SearchReading? Reading, IReadOnlyList<SearchLayerResult> Layers);

/// <summary>An affix class chip: the class and how many candidate cards carry it.</summary>
public sealed record SearchClassFacet(string Class, int Count);

/// <summary>A brand chip.</summary>
public sealed record SearchBrandFacet(Guid BrandId, string Name, int Count);

/// <summary>The cards an identifier names ("Kesin eşleşme"), and which kind of identifier it was.</summary>
public sealed record SearchResolved(SearchMatch By, IReadOnlyList<SearchCard> Cards);

/// <summary>
/// The answer of <c>GET /api/search</c>. <paramref name="StockVisible"/> says whether the caller may see stock (without it
/// the stock column is not drawn at all); <paramref name="ElapsedMs"/> is the time spent in the server, stock included.
/// </summary>
public sealed record SearchResponse(
    string Query,
    SearchKind Kind,
    SearchResolved? Resolved,
    IReadOnlyList<SearchGroup> Groups,
    IReadOnlyList<SearchClassFacet> ClassFacets,
    IReadOnlyList<SearchBrandFacet> BrandFacets,
    IReadOnlyList<string> Notices,
    bool StockVisible,
    long ElapsedMs);

/// <summary>What a scanned or typed code names (<c>GET /api/search/resolve</c>).</summary>
public enum SearchResolveKind
{
    None = 0,
    Product = 1,
    Products = 2,
    Bin = 3,
}

/// <summary>
/// The answer of <c>GET /api/search/resolve</c>: one card, several cards (an alternative code), a bin label (the catalog
/// does not look the bin up: <c>GET /api/bins/resolve</c> does), or nothing.
/// </summary>
public sealed record SearchResolveResult(
    SearchResolveKind Kind, SearchMatch? By, IReadOnlyList<Guid> ProductIds, string? BranchCode, string? BinCode);
