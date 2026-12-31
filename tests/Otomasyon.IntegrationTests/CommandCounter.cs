using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Counts the SQL commands the named DbContext type sends to the test's own database while it lives (an N+1 check), and the rows
/// it reads from their answers: what a search costs, whatever else the computer is doing. The
/// context is matched by its type name, so a module's internal context needs no access from the tests.
/// </summary>
internal sealed class CommandCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly string database;
    private readonly string contextName;
    private readonly IDisposable all;
    private readonly List<IDisposable> listeners = [];
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> texts = new();
    private int count;
    private int rows;

    public CommandCounter(OtomasyonApiFactory factory, string contextName)
    {
        var connection = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")!;
        database = new SqlConnectionStringBuilder(connection).InitialCatalog;
        this.contextName = contextName;
        all = DiagnosticListener.AllListeners.Subscribe(this);
    }

    /// <summary>Runs before each of the commands is sent, on its thread: a test does there what somebody else does at that moment.</summary>
    public Action<string>? Before { get; set; }

    public int Count => Volatile.Read(ref count);

    /// <summary>The commands themselves, in the order they were sent.</summary>
    public IReadOnlyList<string> Texts => [.. texts];

    /// <summary>The rows read; an answer that is read to its end counts one more, the read that found the end.</summary>
    public int Rows => Volatile.Read(ref rows);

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
        if (value.Key == RelationalEventId.CommandExecuting.Name && value.Value is CommandEventData { Context: { } sender } sent && IsWatched(sender))
        {
            texts.Enqueue(sent.Command.CommandText);
            Interlocked.Increment(ref count);
            Before?.Invoke(sent.Command.CommandText);
        }
        else if (value.Key == RelationalEventId.DataReaderDisposing.Name && value.Value is DataReaderDisposingEventData { Context: { } reader } read && IsWatched(reader))
        {
            Interlocked.Add(ref rows, read.ReadCount);
        }
    }

    private bool IsWatched(DbContext context) =>
        context.GetType().Name == contextName
        && string.Equals(context.Database.GetDbConnection().Database, database, StringComparison.OrdinalIgnoreCase);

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
