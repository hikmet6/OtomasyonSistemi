using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Putaway;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The reads behind the putaway lists, watched at the SQL (T2-02 fix round, engine M1–M3): a movement written between the
/// repair's reads never closes a list for good, the batches of a document are found by their index, and the number of
/// queries does not grow with the number of source documents.
/// </summary>
public sealed class PutawayRepairTests(InventorySqlApiFactory factory) : IClassFixture<InventorySqlApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PostingRequest Shelving(StockWorld world, Guid productId, decimal quantity, Guid listId) => new(
        MovementKind.Move,
        [new PostingLine(productId, quantity, From: new StockSource(BinId: world.Incoming()), To: new StockTarget(world.Bin("AA01").Id))],
        Document: new DocumentRef(DocumentKind.PutawayList, listId));

    [Fact]
    public async Task The_last_shelving_written_between_the_repair_s_reads_completes_the_list()
    {
        var (world, product, list) = await PutawayShelveTests.SetUpAsync(factory, inIncoming: 4);
        factory.Sql.BeforeSecond(() => world.PostedAsync(Shelving(world, product.Id, 4, list.Header.Id)), "[StockQuants]", "[StockMovementLines]");

        await world.Admin.PutawayAsync(list.Header.Id);
        var read = await world.Admin.PutawayAsync(list.Header.Id);

        Assert.True(factory.Sql.Ran);
        Assert.Equal((PutawayCloseKind?)PutawayCloseKind.Completed, read.Header.CloseKind);
    }

    [Fact]
    public async Task A_reversal_written_between_the_repair_s_reads_opens_the_list()
    {
        var (world, product, list) = await PutawayShelveTests.SetUpAsync(factory, inIncoming: 4);
        var shelved = await world.PostedAsync(Shelving(world, product.Id, 4, list.Header.Id));
        factory.Sql.BeforeSecond(() => world.ReverseAsync(shelved.MovementId, "Yanlış raf"), "[StockQuants]", "[StockMovementLines]");

        await world.Admin.PutawayAsync(list.Header.Id);
        var read = await world.Admin.PutawayAsync(list.Header.Id);

        Assert.True(factory.Sql.Ran);
        Assert.Equal((true, (PutawayCloseKind?)null, 4m), (read.Header.IsOpen, read.Header.CloseKind, read.Header.Remaining));
    }

    [Fact]
    public async Task The_batches_of_a_document_are_found_by_their_filtered_index()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
        await world.ReceiveIntoIncomingAsync(product.Id, 2, world.Boxed, source: receipt);
        await using var scope = factory.Services.CreateAsyncScope();
        var queries = scope.ServiceProvider.GetRequiredService<PutawayQueries>();

        // With the index forced, SQL Server refuses the query (8622) when it cannot match the kind to the index's filter,
        // as with a parameter; so this does not depend on what the optimizer picks for a small table.
        const string batches = "FROM [inventory].[Batches] AS [b]";
        factory.Sql.Rewrite(sql => sql.Replace(batches, $"{batches} WITH (INDEX([{PutawayModel.BatchSourceIndex}]))", StringComparison.Ordinal));
        try
        {
            var states = await queries.ShelvingStateAsync([new IncomingScope(world.Branch.Id, receipt)], Ct);
            Assert.Equal(ShelvingState.Waiting, states[receipt]);
            Assert.True(factory.Sql.Rewritten);
        }
        finally
        {
            factory.Sql.Rewrite(null);
        }
    }

    [Fact]
    public async Task The_list_page_reads_Gelenler_as_often_for_many_source_documents_as_for_one()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        async Task<PutawayDetail> SourcedAsync(decimal quantity)
        {
            var source = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
            await world.ReceiveIntoIncomingAsync(product.Id, quantity, world.Boxed, source: source);
            return await world.Admin.OpenedAsync(PutawayTestData.Open(world) with { SourceDocument = source });
        }

        await SourcedAsync(1);
        var query = $"branchId={world.Branch.Id}";
        var one = await factory.Sql.CountAsync("[StockQuants]", () => world.Admin.ListAsync(query));
        await SourcedAsync(2);
        await SourcedAsync(3);
        await world.ReceiveIntoIncomingAsync(product.Id, 9, world.Boxed);
        await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        PutawayListPage? page = null;
        var many = await factory.Sql.CountAsync("[StockQuants]", async () => page = await world.Admin.ListAsync(query));

        Assert.Equal(one, many);
        // Each list still counts only its own goods.
        Assert.Equal([9m, 3m, 2m, 1m], page!.Items.Select(i => i.Remaining));
    }
}

/// <summary>The API with its inventory SQL in the test's hands.</summary>
public sealed class InventorySqlApiFactory : OtomasyonApiFactory
{
    internal SqlWatch Sql { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.ConfigureDbContext<InventoryDbContext>((_, options) => options.AddInterceptors(Sql)));
    }
}

/// <summary>Counts, rewrites or interrupts the inventory queries of one test at a time.</summary>
internal sealed class SqlWatch : DbCommandInterceptor
{
    private Func<Task>? step;
    private string[] marks = [];
    private int seen;
    private string? counted;
    private int count;
    private Func<string, string>? rewrite;

    /// <summary>Whether the step of <see cref="BeforeSecond"/> ran.</summary>
    public bool Ran { get; private set; }

    /// <summary>Whether the rewriting changed a query.</summary>
    public bool Rewritten { get; private set; }

    /// <summary>Runs the step once, before the second query that names one of these tables: between two reads that belong together.</summary>
    public void BeforeSecond(Func<Task> action, params string[] tables)
    {
        (marks, seen, Ran) = (tables, 0, false);
        step = action;
    }

    public void Rewrite(Func<string, string>? change) => (rewrite, Rewritten) = (change, false);

    public async Task<int> CountAsync(string table, Func<Task> action)
    {
        (counted, count) = (table, 0);
        await action();
        counted = null;
        return count;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (counted is { } table && command.CommandText.Contains(table, StringComparison.Ordinal))
        {
            Interlocked.Increment(ref count);
        }

        if (rewrite is { } change && change(command.CommandText) is var changed && changed != command.CommandText)
        {
            command.CommandText = changed;
            Rewritten = true;
        }

        if (step is not null && marks.Any(m => command.CommandText.Contains(m, StringComparison.Ordinal)) && Interlocked.Increment(ref seen) == 2
            && Interlocked.Exchange(ref step, null) is { } action)
        {
            await action();
            Ran = true;
        }

        return result;
    }
}
