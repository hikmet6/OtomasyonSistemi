using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Catalog.Writing;

/// <summary>The answer when no stock module is registered: no card has stock, so nothing is locked.</summary>
internal sealed class NoStockUsage : IStockUsage
{
    public Task<bool> HasStockOrMovementsAsync(Guid productId, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public Task<bool> AnyHasFractionalQuantityAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}
