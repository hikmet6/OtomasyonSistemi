using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// One layer of Ürün Ara as it grows with "Daha fazla göster". It offers more only up to what the server can page
/// (<see cref="SearchLayerResult.Kept"/>), and only an empty page ends it: a page that fails leaves the button for another
/// try (review 08 platform M3).
/// </summary>
public sealed class SearchLayerView(SearchLayerResult layer)
{
    private readonly int firstPage = layer.Cards.Count;

    public SearchLayer Layer { get; } = layer.Layer;

    public int Total { get; } = layer.Total;

    public int Kept { get; } = layer.Kept;

    public bool Truncated { get; } = layer.Truncated;

    public List<SearchCard> Cards { get; } = [.. layer.Cards];

    /// <summary>
    /// Where the next page starts on the server: every card the server sent, shown or not. A page made only of cards shown
    /// already (the order moved) still moves it on, so the next click does not ask for the same page (review 08 fix round R8).
    /// </summary>
    public int Skip { get; private set; } = layer.Cards.Count;

    public bool Loading { get; set; }

    /// <summary>
    /// The user opened the layer past its first page, or is opening it: a live read must not fold it back, so the screen
    /// offers Yenile instead (issue 17, K12, review 17 platform I-3).
    /// </summary>
    public bool Touched => Loading || Skip > firstPage;

    public bool Exhausted { get; private set; }

    public bool HasMore => !Exhausted && Skip < Kept;

    /// <summary>How many are shown of how many can be: "30 / 1000+" when the server keeps only the first 1000.</summary>
    public string Count => Truncated ? $"{Cards.Count} / {Kept}+" : $"{Cards.Count} / {Total}";

    /// <summary>Takes the answer of a page call; returns the error to show, or null.</summary>
    public string? Take(ApiResult<SearchResponse> result)
    {
        if (!result.Succeeded)
        {
            return result.ErrorText;
        }

        var page = result.Value?.Groups.FirstOrDefault()?.Layers.FirstOrDefault(l => l.Layer == Layer);
        if (page is null || page.Cards.Count == 0)
        {
            Exhausted = true;
            return null;
        }

        Skip += page.Cards.Count;

        // A card shown already (the order moved between pages: a stock change) is not shown twice.
        Cards.AddRange(page.Cards.Where(c => Cards.All(shown => shown.Id != c.Id)));
        return null;
    }
}
