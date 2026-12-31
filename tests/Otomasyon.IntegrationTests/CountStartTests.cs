using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Starting a shelf count (issue 12): the count and the shelf's lock are written together, once per key; only an active
/// shelf at a location the caller operates at; one open count per shelf, however many start it at once.
/// </summary>
public sealed class CountStartTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<Guid?> LockAsync(Guid binId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Bins.AsNoTracking()
            .Where(b => b.Id == binId).Select(b => b.CountLockId).SingleAsync(Ct);
    }

    [Fact]
    public async Task A_counter_starts_a_count_the_shelf_is_locked_and_the_count_is_blind_and_empty()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var counter = await world.OperatorAsync(CountTestData.Counter);

        using var response = await counter.StartCountAsync(world.Bin("AA01").Id, note: "Açılış kontrolü");
        var count = await CountTestData.ReadAsync<CountDetail>(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/counts/{count.Header.Id}", response.Headers.Location!.OriginalString);
        Assert.Matches("^SAY-[0-9]{6}$", count.Header.Code);
        Assert.Equal((CountStatus.Counting, "AA01", world.Branch.Code, "Açılış kontrolü", 0, false),
            (count.Header.Status, count.Header.BinCode, count.Header.BranchCode, count.Header.Note, count.Header.LineCount, count.Header.IsStale));
        Assert.NotNull(count.Header.StartedByName);
        Assert.Empty(count.Lines);
        Assert.Null(count.ReturnNote);
        Assert.Equal(count.Header.Id, await LockAsync(world.Bin("AA01").Id));
        Assert.True((await InventoryTestData.ListAsync(world.Admin, world.Branch.Id)).Single(b => b.Code == "AA01").CountLocked);
        var sale = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("AA01").Id)]));
        Assert.Equal(CountLockPolicy.ExitMessage, sale.Failure!.Message);
    }

    [Fact]
    public async Task The_same_key_is_one_count_and_another_key_finds_the_shelf_in_count()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var key = StockOperationTestData.NewKey();

        var first = await world.Admin.StartedAsync(world.Bin("AA01").Id, key);
        using var again = await world.Admin.StartCountAsync(world.Bin("AA01").Id, key);
        using var other = await world.Admin.StartCountAsync(world.Bin("AA01").Id);
        using var elsewhere = await world.Admin.StartCountAsync(world.Bin("AA02").Id, key);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((first.Header.Id, first.Header.Code), ((await CountTestData.ReadAsync<CountDetail>(again)).Header.Id, first.Header.Code));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.InCountMessage(first.Header.Code)), await CountTestData.RefusedAsync(other));
        Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), await CountTestData.RefusedAsync(elsewhere));
        Assert.Null(await LockAsync(world.Bin("AA02").Id));
    }

    [Fact]
    public async Task Only_an_active_shelf_is_counted_and_only_where_the_caller_operates()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        using (var passive = await InventoryTestData.PutBinAsync(world.Admin, world.Bin("AA02").Id, "AA02", null, isActive: false))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        var viewer = await world.OperatorAsync(CountTestData.Counter, BranchAccessLevel.View);
        var looker = await world.OperatorAsync([InventoryPermissions.CountsView]);

        using var outgoing = await world.Admin.StartCountAsync(world.Area(BinKind.Outgoing).Id);
        using var inactive = await world.Admin.StartCountAsync(world.Bin("AA02").Id);
        using var missing = await world.Admin.StartCountAsync(Guid.NewGuid());
        using var viewOnly = await viewer.StartCountAsync(world.Bin("AA01").Id);
        using var noPermission = await looker.StartCountAsync(world.Bin("AA01").Id);
        using var noKey = await world.Admin.StartCountAsync(world.Bin("AA01").Id, key: " ");

        Assert.Equal(("binId", CountRules.NotCountableMessage), await StockOperationTestData.FieldErrorAsync(outgoing));
        Assert.Equal(("binId", CountRules.InactiveMessage), await StockOperationTestData.FieldErrorAsync(inactive));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal((HttpStatusCode.Forbidden, CountRules.NoOperateMessage), await CountTestData.RefusedAsync(viewOnly));
        Assert.Equal(HttpStatusCode.Forbidden, noPermission.StatusCode);
        Assert.Equal(("idempotencyKey", CountRules.KeyRequiredMessage), await StockOperationTestData.FieldErrorAsync(noKey));
        Assert.Null(await LockAsync(world.Bin("AA01").Id));
    }

    [Fact]
    public async Task Sixteen_starts_of_one_shelf_at_once_open_one_count_and_one_lock()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);

        var answers = await StartLine.RunAsync(16, async _ =>
        {
            using var response = await world.Admin.StartCountAsync(world.Bin("AA01").Id);
            return response.StatusCode;
        });

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var counts = await db.CountSessions.AsNoTracking().Where(c => c.BinId == world.Bin("AA01").Id).ToListAsync(Ct);
        Assert.Equal(1, answers.Count(a => a == HttpStatusCode.Created));
        Assert.Equal(15, answers.Count(a => a == HttpStatusCode.Conflict));
        Assert.Equal(counts.Single().Id, await LockAsync(world.Bin("AA01").Id));
        Assert.Empty(watch.Lost);
    }

    [Fact]
    public async Task The_same_key_sent_eight_times_at_once_is_one_count()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var key = StockOperationTestData.NewKey();

        var answers = await StartLine.RunAsync(8, async _ =>
        {
            using var response = await world.Admin.StartCountAsync(world.Bin("AA01").Id, key);
            return (response.StatusCode, (await CountTestData.ReadAsync<CountDetail>(response)).Header.Id);
        });

        Assert.Single(answers.Select(a => a.Id).Distinct());
        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        Assert.Equal(answers[0].Id, await LockAsync(world.Bin("AA01").Id));
        Assert.Empty(watch.Lost);
    }
}
