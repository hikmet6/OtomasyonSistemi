using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The count list, detail and summary (issue 12): filtered by state and code, open counts first and the oldest of them on
/// top, only the locations the caller may see, a constant number of queries per page.
/// </summary>
public sealed class CountReadTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_states_filter_the_list_and_open_counts_come_first_the_oldest_on_top()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03", "AA04", "AA05");
        var counting = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var older = await world.Admin.StartedAsync(world.Bin("AA02").Id);
        var pending = await world.Admin.StartedAsync(world.Bin("AA03").Id);
        var done = await world.Admin.StartedAsync(world.Bin("AA04").Id);
        var cancelled = await world.Admin.StartedAsync(world.Bin("AA05").Id);
        await world.BackdateCountAsync(older.Header.Id, TimeSpan.FromHours(2));
        await world.SetCountStateAsync(pending.Header.Id, CountStatus.PendingApproval);
        await world.SetCountStateAsync(done.Header.Id, CountStatus.Approved);
        await world.SetCountStateAsync(cancelled.Header.Id, CountStatus.Cancelled);
        var at = $"?branchId={world.Branch.Id}";

        var open = await world.Admin.CountsAsync(at);
        var all = await world.Admin.CountsAsync(at + "&state=all");

        Assert.Equal([older.Header.Id, counting.Header.Id, pending.Header.Id], open.Items.Select(i => i.Id));
        Assert.Equal(3, open.Total);
        Assert.Equal([pending.Header.Id], (await world.Admin.CountsAsync(at + "&state=pending")).Items.Select(i => i.Id));
        Assert.Equal([done.Header.Id], (await world.Admin.CountsAsync(at + "&state=done")).Items.Select(i => i.Id));
        Assert.Equal([cancelled.Header.Id], (await world.Admin.CountsAsync(at + "&state=cancelled")).Items.Select(i => i.Id));
        Assert.Equal(5, all.Total);
        Assert.Equal([older.Header.Id, counting.Header.Id, pending.Header.Id], all.Items.Take(3).Select(i => i.Id));
        Assert.Equal([done.Header.Id], (await world.Admin.CountsAsync(at + "&state=all&q=aa04")).Items.Select(i => i.Id));
        Assert.Equal([pending.Header.Id], (await world.Admin.CountsAsync(at + $"&state=all&q={pending.Header.Code.ToLowerInvariant()}")).Items.Select(i => i.Id));
        using var wrong = await world.Admin.GetAsync($"/api/counts{at}&state=nothing", Ct);
        using var tooMany = await world.Admin.GetAsync($"/api/counts{at}&take=201", Ct);
        Assert.Equal("state", (await StockOperationTestData.FieldErrorAsync(wrong)).Field);
        Assert.Equal("take", (await StockOperationTestData.FieldErrorAsync(tooMany)).Field);
    }

    [Fact]
    public async Task A_caller_sees_only_the_counts_of_the_locations_it_may_see()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var here = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var there = await other.Admin.StartedAsync(other.Bin("BB01").Id);
        var viewer = await world.OperatorAsync([InventoryPermissions.CountsView], BranchAccessLevel.View);

        var list = await viewer.CountsAsync("?state=all");
        var mine = await viewer.CountAsync(here.Header.Id);
        using var theirs = await viewer.GetAsync($"/api/counts/{there.Header.Id}", Ct);
        using var theirList = await viewer.GetAsync($"/api/counts?branchId={other.Branch.Id}", Ct);
        using var unknown = await viewer.GetAsync($"/api/counts/{Guid.NewGuid()}", Ct);

        Assert.Equal([here.Header.Id], list.Items.Select(i => i.Id));
        Assert.Equal(here.Header.Code, mine.Header.Code);
        Assert.Equal((HttpStatusCode.Forbidden, CountRules.NoAccessMessage), await CountTestData.RefusedAsync(theirs));
        Assert.Equal(HttpStatusCode.Forbidden, theirList.StatusCode);
        Assert.Equal((HttpStatusCode.NotFound, CountRules.NotFoundMessage), await CountTestData.RefusedAsync(unknown));
    }

    [Fact]
    public async Task A_page_of_fifty_counts_takes_as_many_queries_as_a_page_of_five()
    {
        var shelves = Enumerable.Range(1, 50).Select(i => $"Q{i:D2}").ToArray();
        var world = await StockWorld.CreateAsync(factory, true, shelves);
        foreach (var shelf in shelves)
        {
            await world.Admin.StartedAsync(world.Bin(shelf).Id);
        }

        async Task<int> CommandsAsync(int take)
        {
            using var counter = new CommandCounter(factory, "InventoryDbContext");
            var page = await world.Admin.CountsAsync($"?branchId={world.Branch.Id}&take={take}");
            Assert.Equal(take, page.Items.Count);
            return counter.Count;
        }

        Assert.Equal(await CommandsAsync(5), await CommandsAsync(50));
    }

    [Fact]
    public async Task The_summary_counts_the_open_the_pending_and_the_stale_and_says_whether_entries_are_locked()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03", "AA04");
        var stale = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.StartedAsync(world.Bin("AA02").Id);
        var pending = await world.Admin.StartedAsync(world.Bin("AA03").Id);
        var done = await world.Admin.StartedAsync(world.Bin("AA04").Id);
        await world.BackdateCountAsync(stale.Header.Id, TimeSpan.FromHours(CountLimits.StaleHours + 1));
        await world.SetCountStateAsync(pending.Header.Id, CountStatus.PendingApproval);
        await world.SetCountStateAsync(done.Header.Id, CountStatus.Approved);

        var summary = await world.Admin.CountSummaryAsync(world.Branch.Id);
        var listed = (await world.Admin.CountsAsync($"?branchId={world.Branch.Id}")).Items;

        Assert.Equal(new CountSummary(3, 1, 1, LocksEntry: true), summary);
        Assert.Equal([stale.Header.Id], listed.Where(i => i.IsStale).Select(i => i.Id));
        Assert.True((await world.Admin.CountAsync(stale.Header.Id)).Header.IsStale);
    }

    [Fact]
    public async Task A_shelfs_last_count_is_found_by_the_shelf_not_by_a_code_that_contains_it()
    {
        // Review 12, platform M3: "AA1" is in AA10…AA12's codes too; the start question needs AA1's own last count.
        var world = await StockWorld.CreateAsync(factory, true, "AA1", "AA10", "AA11", "AA12");
        var mine = await world.CountedAndApprovedAsync("AA1");
        foreach (var other in new[] { "AA10", "AA11", "AA12" })
        {
            await world.CountedAndApprovedAsync(other);
        }

        var last = (await world.Admin.CountsAsync($"?state=done&branchId={world.Branch.Id}&binId={world.Bin("AA1").Id}&take=1")).Items;

        var only = Assert.Single(last);
        Assert.Equal((mine.Count.Header.Id, world.Bin("AA1").Id), (only.Id, only.BinId));
        Assert.NotNull(only.ReviewedAt);
        Assert.True(only.ReviewedAt >= only.StartedAt);
    }
}

/// <summary>The stale flag follows the clock: a count turns stale once it has been open for a day (issue 12).</summary>
public sealed class CountStaleClockTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    [Fact]
    public async Task A_count_open_for_more_than_a_day_turns_stale()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var before = await world.Admin.CountSummaryAsync(world.Branch.Id);

        factory.Clock.Offset = TimeSpan.FromHours(CountLimits.StaleHours + 1);
        try
        {
            // A session does not outlive the hours it was given: sign in again on the moved clock.
            using var admin = await factory.SignedInAsAdministratorAsync();
            var after = await admin.CountSummaryAsync(world.Branch.Id);
            var detail = await admin.CountAsync(count.Header.Id);

            Assert.Equal((1, 0), (before.Open, before.Stale));
            Assert.Equal((1, 1), (after.Open, after.Stale));
            Assert.True(detail.Header.IsStale);
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
        }
    }
}
