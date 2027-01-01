using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>The stock cards a quote is written with, each read once, with the names of their units and brands.</summary>
public sealed class QuoteCards(ISearchClient search, ICatalogClient catalog)
{
    /// <summary>The reads that go out at once for a quote with many cards.</summary>
    private const int AtOnce = 6;

    private readonly Dictionary<Guid, QuoteCard> cards = [];
    private Dictionary<Guid, string> units = [];
    private Dictionary<Guid, string> brands = [];

    /// <summary>The units a line of free text may be in.</summary>
    public IReadOnlyList<QuoteUnit> Units { get; private set; } = [];

    public IReadOnlyDictionary<Guid, string> Brands => brands;

    /// <summary>Reads the units and the brands; the answer that failed, or that it worked.</summary>
    public async Task<ApiResult> LoadAsync()
    {
        var (unitTask, brandTask) = (catalog.GetUnitsAsync(), catalog.GetBrandsAsync());
        var (unitList, brandList) = (await unitTask, await brandTask);
        if (!unitList.Succeeded || !brandList.Succeeded)
        {
            return unitList.Succeeded ? brandList : unitList;
        }

        units = unitList.Value!.ToDictionary(u => u.Id, u => u.Name);
        brands = brandList.Value!.ToDictionary(b => b.Id, b => b.Name);
        Units = [.. unitList.Value!.Select(u => new QuoteUnit(u.Id, u.Name, 1m))];
        return ApiResult.Ok;
    }

    public async Task<ApiResult<QuoteCard>> ReadAsync(Guid id)
    {
        if (cards.TryGetValue(id, out var known))
        {
            return ApiResult<QuoteCard>.Success(known);
        }

        var read = await search.GetProductAsync(id);
        return read.Succeeded
            ? ApiResult<QuoteCard>.Success(cards[id] = QuoteCard.Of(read.Value!, units, brands))
            : ApiResult<QuoteCard>.Failed(read);
    }

    /// <summary>Tells the loaded lines their cards, for their other units; one that cannot be read keeps the unit it has.</summary>
    public async Task IntroduceAsync(IReadOnlyList<QuoteOfferModel> offers)
    {
        foreach (var some in offers.Select(o => o.ProductId).OfType<Guid>().Distinct().Chunk(AtOnce))
        {
            await Task.WhenAll(some.Select(ReadAsync));
        }

        foreach (var offer in offers)
        {
            if (offer.ProductId is { } id && cards.TryGetValue(id, out var card))
            {
                offer.Know(card);
            }
        }
    }
}
