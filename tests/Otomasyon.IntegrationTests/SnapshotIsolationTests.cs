using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Replenishment;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Modules.Reporting;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Purchasing;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Every module takes its connections from one pool, and a connection keeps the isolation level of its last transaction (review of
/// T2-07, E-5): whatever reads in a snapshot gives its connection back as it was.
/// </summary>
public sealed class SnapshotIsolationTests(SnapshotApiFactory factory) : IClassFixture<SnapshotApiFactory>
{
    private const int ReadCommitted = 2;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public enum Reading
    {
        /// <summary>One answer of a screen.</summary>
        Suggestion = 1,

        InventoryExport = 2,

        ReportingExport = 3,

        /// <summary>One answer that another module's context reads a part of, on the same connection (Alım Önerisi, T2-12).</summary>
        Purchase = 4,
    }

    public enum Ending
    {
        Done = 1,
        Cancelled = 2,
        Failed = 3,

        /// <summary>The export stops between two pages.</summary>
        Left = 4,
    }

    [Theory]
    [InlineData(Reading.Suggestion, Ending.Done)]
    [InlineData(Reading.Suggestion, Ending.Cancelled)]
    [InlineData(Reading.Suggestion, Ending.Failed)]
    [InlineData(Reading.InventoryExport, Ending.Done)]
    [InlineData(Reading.InventoryExport, Ending.Cancelled)]
    [InlineData(Reading.InventoryExport, Ending.Failed)]
    [InlineData(Reading.InventoryExport, Ending.Left)]
    [InlineData(Reading.ReportingExport, Ending.Done)]
    [InlineData(Reading.ReportingExport, Ending.Cancelled)]
    [InlineData(Reading.ReportingExport, Ending.Failed)]
    [InlineData(Reading.ReportingExport, Ending.Left)]
    [InlineData(Reading.Purchase, Ending.Done)]
    [InlineData(Reading.Purchase, Ending.Cancelled)]
    [InlineData(Reading.Purchase, Ending.Failed)]
    public async Task A_snapshot_leaves_no_connection_behind_in_it(Reading reading, Ending ending)
    {
        var route = await RouteAsync();
        using var user = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var inside = 0;
        if (ending is Ending.Cancelled or Ending.Failed)
        {
            // The second query, so that the transaction has begun; Alım Önerisi asks for these two after the other module has read.
            factory.Sql.BeforeSecond(
                async () =>
                {
                    inside = (await ConnectionsAsync()).Count(c => c.Level != ReadCommitted);
                    if (ending == Ending.Failed)
                    {
                        throw new InvalidDataException("Yarıda kaldı.");
                    }

                    await user.CancelAsync();
                },
                reading switch
                {
                    Reading.ReportingExport => ["[reporting]", "[StockQuants]"],
                    Reading.Purchase => ["[PendingReceipts]", "[reporting].[Cards]"],
                    _ => ["[inventory].[Transfer", "[StockQuants]"],
                });
        }

        var read = ReadAsync(route, reading, ending == Ending.Left, user.Token);
        switch (ending)
        {
            case Ending.Cancelled:
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
                Assert.Equal(1, inside);
                break;
            case Ending.Failed:
                Assert.Equal("Yarıda kaldı.", (await Assert.ThrowsAsync<InvalidDataException>(() => read)).Message);
                Assert.Equal(1, inside);
                break;
            default:
                await read;
                break;
        }

        await AssertReadCommittedAsync();
    }

    /// <summary>When the level cannot be set back the connection is closed for good; the answer, or the reading's own error, is still given.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_connection_whose_level_cannot_be_set_back_does_not_return(bool failed)
    {
        var route = await RouteAsync();
        var used = Guid.Empty;
        factory.Resets.Broken = true;
        try
        {
            factory.Sql.BeforeSecond(
                async () =>
                {
                    used = Assert.Single(await ConnectionsAsync(), c => c.Level != ReadCommitted).Id;
                    if (failed)
                    {
                        throw new InvalidDataException("Yarıda kaldı.");
                    }
                },
                "[StockQuants]", "[inventory].[Transfer");
            var read = ReadAsync(route, Reading.Suggestion, false, Ct);
            if (failed)
            {
                Assert.Equal("Yarıda kaldı.", (await Assert.ThrowsAsync<InvalidDataException>(() => read)).Message);
            }
            else
            {
                await read;
            }

            Assert.True(factory.Resets.Refused);
        }
        finally
        {
            factory.Resets.Broken = false;
        }

        // The server may need a moment to forget it.
        for (var i = 0; i < 100 && (await ConnectionsAsync()).Any(c => c.Id == used); i++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.NotEqual(Guid.Empty, used);
        Assert.DoesNotContain(await ConnectionsAsync(), c => c.Id == used);
    }

    /// <summary>A transaction somebody else has begun is read in and left to them.</summary>
    [Fact]
    public async Task A_transaction_of_the_caller_is_not_ended()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var snapshot = scope.ServiceProvider.GetRequiredService<SnapshotReads<InventoryDbContext>>();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Ct);
        Assert.Equal(1, await snapshot.ReadAsync(() => Task.FromResult(1), Ct));
        Assert.Empty(await snapshot.PageAsync(1, () => Task.FromResult<IReadOnlyList<IReadOnlyList<object?>>>([]), Ct));
        Assert.Same(transaction, db.Database.CurrentTransaction);
        await AssertReadCommittedAsync();
    }

    /// <summary>
    /// The harm: "Reddet" while another decision on the same report is being written. It waits for that one, and then says that the
    /// report is decided; on a connection left in SNAPSHOT its update failed (3960) and the answer was 500.
    /// </summary>
    [Fact]
    public async Task A_rejection_that_waited_for_another_decision_says_that_it_is_decided()
    {
        var route = await RouteAsync();
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 4);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        using var reporting = await route.Source.Admin.ReportSurplusAsync(
            route.Document.Id, new ReportSurplusRequest(StockOperationTestData.NewKey(), product, 1));
        var report = (await PickingTestData.ReadAsync<TransferDetail>(reporting)).Surpluses[0];

        await using var scope = factory.Services.CreateAsyncScope();
        await using var other = new SqlConnection(scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.GetConnectionString());
        await other.OpenAsync(Ct);
        await using var deciding = (SqlTransaction)await other.BeginTransactionAsync(Ct);
        await using var decide = new SqlCommand(
            "UPDATE [inventory].[TransferSurpluses] SET [State] = 3, [ResolveReason] = N'Bizim değil', [ResolvedAt] = SYSDATETIMEOFFSET() WHERE [Id] = @id", other, deciding);
        decide.Parameters.AddWithValue("@id", report.Id);
        Assert.Equal(1, await decide.ExecuteNonQueryAsync(Ct));

        // Only now, with the deciding connection taken: every connection the rejection may get has been in a snapshot.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => route.SuggestedAsync()));

        var rejecting = route.Source.Admin.RejectSurplusAsync(route.Document.Id, report.Id, "Bizden çıkmadı");
        await using var waiting = new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID", other, deciding);
        for (var i = 0; i < 100 && (int)(await waiting.ExecuteScalarAsync(Ct))! == 0; i++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.Equal(1, await waiting.ExecuteScalarAsync(Ct));
        await deciding.CommitAsync(Ct);
        using var answer = await rejecting;
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Contains(TransferService.SurplusResolvedMessage, await answer.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>Two locations with a card the second is short of, two movements and two transfers: more than a page of one row each.</summary>
    private async Task<TransferRoute> RouteAsync()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 20, 30)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        await route.Source.ReceiveAsync(product, "A-02", 5);
        await route.OpenedAsync(new TransferProduct(product, 1));
        await route.OpenedAsync(new TransferProduct(product, 1));
        return route;
    }

    private Task<int> ReadAsync(TransferRoute route, Reading reading, bool firstPageOnly, CancellationToken cancellationToken) =>
        AsUser.RunAsync(factory, route.Source.AdminId, async services =>
        {
            if (reading is Reading.Suggestion or Reading.Purchase)
            {
                try
                {
                    if (reading == Reading.Purchase)
                    {
                        var purchase = await services.GetRequiredService<PurchaseQueries>().ListAsync(new ReportQuery(new Dictionary<string, string> { ["all"] = "true" }), cancellationToken);
                        Assert.NotEqual(0, purchase.Total);
                        return purchase.Total;
                    }

                    var (list, _) = await services.GetRequiredService<ReplenishmentService>().SuggestAsync(route.Source.Branch.Id, route.Target.Branch.Id, null, cancellationToken);
                    return list!.Items.Count;
                }
                finally
                {
                    if (!factory.Resets.Broken)
                    {
                        await AssertReadCommittedAsync(); // at once, not only with the request
                    }
                }
            }

            var source = services.GetServices<IExportSource>().Single(s => s.Key == (reading == Reading.InventoryExport ? "transferler" : "hareketler"));
            var context = new ExportContext(services.GetRequiredService<IImportPermissions>(), new Dictionary<string, string> { ["branchId"] = route.Source.Branch.Id.ToString() });
            var rows = 0;
            while (true)
            {
                var page = await source.ReadPageAsync(context, rows, 1, cancellationToken);
                rows += page.Count;
                if (firstPageOnly || page.Count < 1)
                {
                    Assert.Equal(firstPageOnly ? 1 : 2, rows);
                    return rows;
                }
            }
        });

    private sealed record Connection(Guid Id, int Level);

    /// <summary>The isolation level of every connection to this database, those that wait in the pool too.</summary>
    private async Task<List<Connection>> ConnectionsAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database
            .SqlQueryRaw<Connection>(
                """
                SELECT c.[connection_id] AS [Id], CAST(s.[transaction_isolation_level] AS int) AS [Level]
                FROM sys.dm_exec_sessions s JOIN sys.dm_exec_connections c ON c.[session_id] = s.[session_id]
                WHERE s.[is_user_process] = 1 AND s.[database_id] = DB_ID()
                """)
            .ToListAsync(CancellationToken.None);
    }

    private async Task AssertReadCommittedAsync() =>
        Assert.All(await ConnectionsAsync(), c => Assert.Equal(ReadCommitted, c.Level));
}

/// <summary>Watches the queries of Inventory and Reporting, and can refuse to set the isolation level back.</summary>
public sealed class SnapshotApiFactory : OtomasyonApiFactory
{
    internal SqlWatch Sql { get; } = new();

    internal ResetBreaker Resets { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services
            .ConfigureDbContext<ReportingDbContext>((_, options) => options.AddInterceptors(Sql))
            .ConfigureDbContext<InventoryDbContext>((_, options) => options.AddInterceptors(Sql, Resets)));
    }
}

internal sealed class ResetBreaker : DbCommandInterceptor
{
    public bool Broken { get; set; }

    public bool Refused { get; private set; }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Broken && command.CommandText.Contains("ISOLATION LEVEL", StringComparison.Ordinal))
        {
            Refused = true;
            throw new InvalidOperationException("Bağlantı koptu.");
        }

        return ValueTask.FromResult(result);
    }
}
