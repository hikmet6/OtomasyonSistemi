using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>
/// The catalog's live signals (issue 17, K3): a saved or recomputed card names its products (more than fifty make the
/// signal wide); definitions, a base code and the reference data change what many cards read, so they send a wide
/// signal. One place for the card screen, the recompute, the dictionary and the imports that go through the feed.
/// </summary>
internal sealed class LiveCatalogSubscriber(ILiveSignals live) : ICatalogChangeSubscriber
{
    public Task ProductsChangedAsync(IReadOnlyCollection<Guid> productIds)
    {
        live.Publish(new LiveSignal(LiveTopic.Catalog, [.. productIds], [], []));
        return Task.CompletedTask;
    }

    public Task DefinitionsChangedAsync() => Wide();

    public Task BaseCodeSavedAsync(Guid baseCodeId) => Wide();

    public Task ReferenceDataChangedAsync() => Wide();

    private Task Wide()
    {
        live.Publish(LiveSignal.Everything(LiveTopic.Catalog));
        return Task.CompletedTask;
    }
}
