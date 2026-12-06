using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The API with a stand-in for stock (issue 10 is not there yet): the test says which bins hold stock or have
/// movements, and the bin rules (no deactivating a bin with stock, no deleting one with history) answer to that.
/// </summary>
public sealed class BinUsageApiFactory : OtomasyonApiFactory
{
    internal FakeBinUsage Usage { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IBinUsage>(Usage));
    }
}

internal sealed class FakeBinUsage : IBinUsage
{
    public ConcurrentDictionary<Guid, bool> WithStock { get; } = new();

    public ConcurrentDictionary<Guid, bool> WithMovements { get; } = new();

    public Task<bool> HasStockAsync(Guid binId, CancellationToken cancellationToken = default) =>
        Task.FromResult(WithStock.ContainsKey(binId));

    public Task<bool> HasMovementsAsync(Guid binId, CancellationToken cancellationToken = default) =>
        Task.FromResult(WithMovements.ContainsKey(binId));
}
