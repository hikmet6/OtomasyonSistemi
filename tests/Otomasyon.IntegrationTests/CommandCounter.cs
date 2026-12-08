using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Counts the SQL commands the named DbContext type sends to the test's own database while it lives (an N+1 check). The
/// context is matched by its type name, so a module's internal context needs no access from the tests.
/// </summary>
internal sealed class CommandCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly string database;
    private readonly string contextName;
    private readonly IDisposable all;
    private readonly List<IDisposable> listeners = [];
    private int count;

    public CommandCounter(OtomasyonApiFactory factory, string contextName)
    {
        var connection = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")!;
        database = new SqlConnectionStringBuilder(connection).InitialCatalog;
        this.contextName = contextName;
        all = DiagnosticListener.AllListeners.Subscribe(this);
    }

    public int Count => Volatile.Read(ref count);

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == DbLoggerCategory.Name)
        {
            lock (listeners)
            {
                listeners.Add(value.Subscribe(this));
            }
        }
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key == RelationalEventId.CommandExecuting.Name
            && value.Value is CommandEventData { Context: { } context }
            && context.GetType().Name == contextName
            && string.Equals(context.Database.GetDbConnection().Database, database, StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref count);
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
        all.Dispose();
        lock (listeners)
        {
            listeners.ForEach(l => l.Dispose());
        }
    }
}
