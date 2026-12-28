using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Counts the commands of one database that lost a deadlock (1205) while it lives. The engine and the services start over after
/// one, so a race would pass although two of them lock in opposite order; a test that watches asks for none.
/// </summary>
internal sealed class DeadlockWatch : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly string database;
    private readonly ConcurrentBag<IDisposable> subscriptions = [];
    private readonly ConcurrentQueue<string> lost = [];

    private DeadlockWatch(string database)
    {
        this.database = database;
        subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
    }

    /// <summary>The commands that lost, in order.</summary>
    public IReadOnlyCollection<string> Lost => lost;

    public static async Task<DeadlockWatch> StartAsync(StockWorld world) =>
        new(await world.InventoryAsync(db => Task.FromResult(db.Database.GetDbConnection().Database)));

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == DbLoggerCategory.Name)
        {
            subscriptions.Add(value.Subscribe(this));
        }
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key == RelationalEventId.CommandError.Name && value.Value is CommandErrorEventData { Exception: SqlException { Number: 1205 } } error
            && error.Command.Connection?.Database == database)
        {
            lost.Enqueue(error.Command.CommandText);
        }
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose()
    {
        while (subscriptions.TryTake(out var subscription))
        {
            subscription.Dispose();
        }
    }
}
