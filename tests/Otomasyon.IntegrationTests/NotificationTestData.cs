using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>Reads of the stored notifications (T2-13) for the tests.</summary>
internal static class NotificationTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The notifications of the world's location, the oldest first.</summary>
    public static Task<List<Notification>> NotificationsAsync(this StockWorld world) =>
        world.InventoryAsync(db => db.Notifications.AsNoTracking().Where(n => n.BranchId == world.Branch.Id).OrderBy(n => n.Id).ToListAsync(Ct));

    /// <summary>The same as (kind, document, sequence).</summary>
    public static async Task<List<(NotificationKind Kind, Guid DocumentId, int Sequence)>> NotedAsync(this StockWorld world) =>
        [.. (await world.NotificationsAsync()).Select(n => (n.Kind, n.DocumentId, n.Sequence))];
}

/// <summary>
/// The API with a live publisher that only keeps what it was told, and how many notifications of the signal's locations were
/// committed at that moment.
/// </summary>
public sealed class NotificationApiFactory : OtomasyonApiFactory
{
    private readonly List<(LiveSignal Signal, LivePace Pace, int Committed)> signals = [];
    private readonly Lock gate = new();

    /// <summary>The notification signals so far.</summary>
    internal IReadOnlyList<(LiveSignal Signal, LivePace Pace, int Committed)> Signals
    {
        get
        {
            lock (gate)
            {
                return [.. signals];
            }
        }
    }

    internal int SignalsAt(StockWorld world) => Signals.Count(s => s.Signal.BranchIds.Contains(world.Branch.Id));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<ILiveSignals>(new Recorder(this))));
    }

    private int Committed(IReadOnlyList<Guid> branches)
    {
        using var connection = new SqlConnection(Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
        connection.Open();
        using var command = connection.CreateCommand();
        // Rows of a transaction that is still open are locked, and skipped.
        command.CommandText = $"SELECT COUNT(*) FROM inventory.Notifications WITH (READCOMMITTEDLOCK, READPAST) WHERE BranchId IN ({string.Join(", ", branches.Select(b => $"'{b}'"))})";
        return (int)command.ExecuteScalar()!;
    }

    private sealed class Recorder(NotificationApiFactory owner) : ILiveSignals
    {
        public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
        {
            if (signal.Topic != LiveTopic.Notifications)
            {
                return;
            }

            var committed = owner.Committed(signal.BranchIds);
            lock (owner.gate)
            {
                owner.signals.Add((signal, pace, committed));
            }
        }
    }
}
