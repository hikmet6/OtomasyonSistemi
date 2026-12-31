using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Makes a command of the inventory context lose a real deadlock (1205): its transaction and another one each hold a row of a
/// table of this test's own and then ask for the other's; the other one has the higher priority, so SQL Server always ends the
/// application's, and rolls back what it wrote before. A command sent without a transaction gets one of its own, as SQL Server
/// gives it.
/// </summary>
internal sealed class DeadlockMaker(Func<string> connectionString) : DbCommandInterceptor
{
    private string verb = string.Empty;
    private string table = string.Empty;
    private (string Verb, string Table)? after;
    private bool reached;
    private int left;
    private Func<Task>? meanwhile;
    private Task other = Task.CompletedTask;

    /// <summary>How many deadlocks were made since <see cref="ArmAsync"/>.</summary>
    public int Made { get; private set; }

    /// <summary>
    /// The next <paramref name="times"/> commands with this verb on this inventory table lose; with <paramref name="onlyAfter"/> each
    /// of them is the first one behind a command with that verb on that table, looked for anew after every loss.
    /// <paramref name="doneMeanwhile"/> is what somebody else does before the last of them loses, after the step has read what it
    /// decides on.
    /// </summary>
    public async Task ArmAsync(
        string onVerb, string onTable, int times, (string Verb, string Table)? onlyAfter = null, Func<Task>? doneMeanwhile = null)
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync();
        await RunAsync(connection, null,
            "IF OBJECT_ID('dbo.DeadlockBait') IS NULL BEGIN CREATE TABLE dbo.DeadlockBait (Id int PRIMARY KEY, N int NOT NULL); INSERT dbo.DeadlockBait VALUES (1, 0), (2, 0); END");
        (verb, table, left, Made, meanwhile) = (onVerb + " ", $"[inventory].[{onTable}]", times, 0, doneMeanwhile);
        (after, reached) = (onlyAfter, onlyAfter is null);
    }

    public void Disarm() => left = 0;

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await MakeAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await MakeAsync(command);
        return result;
    }

    private async Task MakeAsync(DbCommand command)
    {
        if (left == 0)
        {
            return;
        }

        if (!reached)
        {
            reached = Is(command, after!.Value.Verb + " ", $"[inventory].[{after.Value.Table}]");
            return;
        }

        if (!Is(command, verb, table))
        {
            return;
        }

        reached = after is null;
        left--;
        Made++;
        if (left == 0 && meanwhile is not null)
        {
            await meanwhile();
        }

        await other;
        var connection = new SqlConnection(connectionString());
        await connection.OpenAsync();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await RunAsync(connection, transaction, "SET DEADLOCK_PRIORITY HIGH; UPDATE dbo.DeadlockBait SET N += 1 WHERE Id = 2;");
        await RunAsync((SqlConnection)command.Connection!, (SqlTransaction?)command.Transaction,
            (command.Transaction is null ? "BEGIN TRANSACTION; " : string.Empty) + "UPDATE dbo.DeadlockBait SET N += 1 WHERE Id = 1;");
        other = FinishAsync(connection, transaction);
        command.CommandText = "UPDATE dbo.DeadlockBait SET N += 1 WHERE Id = 2;\n" + command.CommandText;
    }

    private static bool Is(DbCommand command, string verb, string table) =>
        command.CommandText.Contains(verb, StringComparison.Ordinal) && command.CommandText.Contains(table, StringComparison.Ordinal);

    private static async Task FinishAsync(SqlConnection connection, SqlTransaction transaction)
    {
        await using (connection)
        {
            await using (transaction)
            {
                await RunAsync(connection, transaction, "UPDATE dbo.DeadlockBait SET N += 1 WHERE Id = 1; SET DEADLOCK_PRIORITY NORMAL;");
                await transaction.RollbackAsync();
            }
        }
    }

    private static async Task RunAsync(SqlConnection connection, SqlTransaction? transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        (command.Transaction, command.CommandText) = (transaction, sql);
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>The API with a <see cref="DeadlockMaker"/> on the inventory context.</summary>
public sealed class DeadlockApiFactory : OtomasyonApiFactory
{
    public DeadlockApiFactory() => Deadlocks = new DeadlockMaker(() => DatabaseConnection);

    internal DeadlockMaker Deadlocks { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.ConfigureDbContext<InventoryDbContext>((_, options) => options.AddInterceptors(Deadlocks)));
    }
}
