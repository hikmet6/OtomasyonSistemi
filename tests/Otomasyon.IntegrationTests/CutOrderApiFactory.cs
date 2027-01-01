using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel.Live;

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
            Wrap<ICompanyDirectory>(services, inner => new WatchedCompany(inner, Cuts));
            Wrap<ILiveSignals>(services, inner => new HeardSignals(inner, Cuts));
        });
    }

    private static void Wrap<T>(IServiceCollection services, Func<T, T> wrap)
        where T : class
    {
        var real = services.Single(s => s.ServiceType == typeof(T));
        services.Remove(real);
        services.Add(new ServiceDescriptor(
            typeof(T), provider => wrap((T)(real.ImplementationFactory?.Invoke(provider) ?? ActivatorUtilities.CreateInstance(provider, real.ImplementationType!))), real.Lifetime));
    }

    /// <summary>The second step of an order begins by asking for the company, and it alone asks with a token nobody can cancel.</summary>
    private sealed class WatchedCompany(ICompanyDirectory inner, OrderCuts cuts) : ICompanyDirectory
    {
        public async Task<Guid> GetCompanyIdAsync(CancellationToken cancellationToken = default)
        {
            if (!cancellationToken.CanBeCanceled && Interlocked.Exchange(ref cuts.BeforeSecondStep, null) is { } act)
            {
                await act();
            }

            return await inner.GetCompanyIdAsync(cancellationToken);
        }

        public Task<string> GetCompanyNameAsync(CancellationToken cancellationToken = default) => inner.GetCompanyNameAsync(cancellationToken);
    }

    private sealed class HeardSignals(ILiveSignals inner, OrderCuts cuts) : ILiveSignals
    {
        public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
        {
            cuts.Signals.Enqueue(signal);
            inner.Publish(signal, pace);
        }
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

    /// <summary>Done once, between the two steps.</summary>
    public Func<Task>? BeforeSecondStep;

    /// <summary>Everything published, in its order.</summary>
    public ConcurrentQueue<LiveSignal> Signals { get; } = new();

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
