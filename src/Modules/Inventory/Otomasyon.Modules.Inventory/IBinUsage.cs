namespace Otomasyon.Modules.Inventory;

/// <summary>
/// Whether a bin holds or ever held stock. Stock and movements arrive with issue 10, which registers the real
/// answer; until then <see cref="NoBinUsage"/> says no to both. The bin rules ask it before deactivating
/// (stock) or deleting (stock or movements) a bin.
/// </summary>
internal interface IBinUsage
{
    Task<bool> HasStockAsync(Guid binId, CancellationToken cancellationToken = default);

    Task<bool> HasMovementsAsync(Guid binId, CancellationToken cancellationToken = default);
}

/// <summary>The answer before stock exists: no bin holds or held anything.</summary>
internal sealed class NoBinUsage : IBinUsage
{
    public Task<bool> HasStockAsync(Guid binId, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public Task<bool> HasMovementsAsync(Guid binId, CancellationToken cancellationToken = default) => Task.FromResult(false);
}
