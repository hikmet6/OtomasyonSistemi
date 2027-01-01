using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Where the way from a quote to an order is cut.</summary>
public enum OrderCut
{
    None,
    AfterPending,
    AfterOrder,
    AfterCustomer,
}

/// <summary>The API with a way from a quote to an order that a test may cut once, or act in the middle of.</summary>
public sealed class CutOrderApiFactory : OtomasyonApiFactory
{
    internal OrderCuts Cuts { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            Wrap<ICustomerOrders>(services, inner => new CutOrders(inner, Cuts));
            Wrap<IPartyConversion>(services, inner => new CutConversion(inner, Cuts));
        });
    }

    private static void Wrap<T>(IServiceCollection services, Func<T, T> wrap)
        where T : class
    {
        var real = services.Single(s => s.ServiceType == typeof(T));
        services.Remove(real);
        services.AddScoped(provider => wrap((T)(real.ImplementationFactory?.Invoke(provider) ?? ActivatorUtilities.CreateInstance(provider, real.ImplementationType!))));
    }

    private sealed class CutOrders(ICustomerOrders inner, OrderCuts cuts) : ICustomerOrders
    {
        public async Task<CustomerOrderResult> CreateAsync(NewCustomerOrder order, CancellationToken cancellationToken = default)
        {
            cuts.At(OrderCut.AfterPending);
            var result = await inner.CreateAsync(order, cancellationToken);
            if (result.Order is not null)
            {
                cuts.At(OrderCut.AfterOrder);
                if (Interlocked.Exchange(ref cuts.Meanwhile, null) is { } act)
                {
                    await act();
                }
            }

            return result;
        }

        public Task<IReadOnlyDictionary<Guid, CustomerOrderState>> FindStatesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
            inner.FindStatesAsync(ids, cancellationToken);
    }

    private sealed class CutConversion(IPartyConversion inner, OrderCuts cuts) : IPartyConversion
    {
        public async Task<PartyConversionResult> MakeCustomerAsync(Guid id, CancellationToken cancellationToken = default)
        {
            var result = await inner.MakeCustomerAsync(id, cancellationToken);
            cuts.At(OrderCut.AfterCustomer);
            return result;
        }
    }
}

internal sealed class OrderCuts
{
    /// <summary>Done once, between the order and the customer.</summary>
    public Func<Task>? Meanwhile;

    /// <summary>The next request is cut there, once.</summary>
    public OrderCut Next { get; set; }

    public void At(OrderCut place)
    {
        if (Next == place)
        {
            Next = OrderCut.None;
            throw new CutException();
        }
    }
}

public sealed class CutException : Exception;
