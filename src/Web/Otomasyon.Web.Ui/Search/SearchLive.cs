using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// Which live signals Ürün Ara reads its answer again for (issue 17, K12): those that name a card it shows, in a layer or
/// as the exact match (T2-03 polish round, P-2).
/// </summary>
public static class SearchLive
{
    public static bool Concerns(LiveSignal signal, SearchResponse? answer, IEnumerable<SearchLayerView> layers) =>
        answer is not null && LiveMatch.TouchesAny(signal, layers.SelectMany(l => l.Cards).Concat(answer.Resolved?.Cards ?? []).Select(c => c.Id));
}
