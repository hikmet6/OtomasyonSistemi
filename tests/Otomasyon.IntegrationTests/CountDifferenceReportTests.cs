using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Sayım Farkları (issue 12): the keys of approved counts that differ, the latest first, filtered by location, day, card
/// and shelf; nothing of a count still waiting or of one that closed without a difference; no price or cost.
/// </summary>
public sealed class CountDifferenceReportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<CountDifferenceList> ReportAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<CountDifferenceList>("/api/counts/differences" + query, Ct))!;

    [Fact]
    public async Task Only_the_differing_keys_of_approved_counts_are_reported_with_what_was_counted_and_why()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03");
        var bearing = await world.BearingAsync();
        var same = await world.GreaseAsync();
        var found = await world.GreaseAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5, condition: world.Boxed);
        await world.ReceiveAsync(same.Id, "AA01", 2);
        await world.ReceiveAsync(same.Id, "AA02", 2);
        await world.ReceiveAsync(bearing.Id, "AA03", 1, condition: world.Boxed);
        var (count, _) = await world.CountedAndApprovedAsync("AA01",
            CountTestData.Pile(bearing.Id, 3, world.Boxed), CountTestData.Pile(same.Id, 2), CountTestData.Pile(found.Id, 1));
        await world.CountedAndApprovedAsync("AA02", CountTestData.Pile(same.Id, 2));
        var waiting = await world.Admin.StartedAsync(world.Bin("AA03").Id);
        await world.Admin.SubmittedAsync(waiting.Header.Id, confirmEmpty: true);

        var report = await ReportAsync(world.Admin, $"?branchId={world.Branch.Id}");

        Assert.Equal(2, report.Total);
        var short_ = report.Items.Single(r => r.ProductId == bearing.Id);
        Assert.Equal((count.Header.Code, "AA01", world.Branch.Code, "Kutulu", 5m, 3m, -2m, "Sayım farkı"),
            (short_.SessionCode, short_.BinCode, short_.BranchCode, short_.ConditionName, short_.System, short_.Counted, short_.Difference, short_.Reason));
        Assert.Equal(bearing.InternalCode, short_.InternalCode);
        Assert.NotNull(short_.ApprovedByName);
        Assert.Equal((0m, 1m, 1m), (report.Items.Single(r => r.ProductId == found.Id).System, report.Items.Single(r => r.ProductId == found.Id).Counted,
            report.Items.Single(r => r.ProductId == found.Id).Difference));
        Assert.DoesNotContain(report.Items, r => r.ProductId == same.Id);
    }

    [Fact]
    public async Task The_filters_narrow_the_report_by_card_shelf_and_day()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var one = await world.GreaseAsync();
        var two = await world.GreaseAsync();
        await world.ReceiveAsync(one.Id, "AA01", 3);
        await world.ReceiveAsync(two.Id, "AA02", 3);
        await world.CountedAndApprovedAsync("AA01", CountTestData.Pile(one.Id, 1));
        await world.CountedAndApprovedAsync("AA02", CountTestData.Pile(two.Id, 2));
        var at = $"?branchId={world.Branch.Id}";
        var today = IstanbulDate.Today(TimeProvider.System).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var tomorrow = IstanbulDate.Today(TimeProvider.System).AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal([one.Id], (await ReportAsync(world.Admin, at + $"&productId={one.Id}")).Items.Select(r => r.ProductId));
        Assert.Equal([two.Id], (await ReportAsync(world.Admin, at + $"&binId={world.Bin("AA02").Id}")).Items.Select(r => r.ProductId));
        Assert.Equal(2, (await ReportAsync(world.Admin, at + $"&from={today}&to={today}")).Total);
        Assert.Equal(0, (await ReportAsync(world.Admin, at + $"&from={tomorrow}")).Total);
        Assert.Single((await ReportAsync(world.Admin, at + "&take=1")).Items);
        using var backwards = await world.Admin.GetAsync($"/api/counts/differences{at}&from={tomorrow}&to={today}", Ct);
        Assert.Equal("to", (await StockOperationTestData.FieldErrorAsync(backwards)).Field);
    }

    [Fact]
    public async Task Only_the_holder_of_the_report_permission_reads_it_and_only_for_the_locations_it_sees()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 3);
        await other.ReceiveAsync(grease.Id, "BB01", 3);
        await world.CountedAndApprovedAsync("AA01", CountTestData.Pile(grease.Id, 1));
        await other.CountedAndApprovedAsync("BB01", CountTestData.Pile(grease.Id, 1));
        var reader = await world.OperatorAsync([InventoryPermissions.CountsDifferences], BranchAccessLevel.View);
        var counter = await world.OperatorAsync(CountTestData.Counter);

        var seen = await ReportAsync(reader, $"?productId={grease.Id}");
        using var theirs = await reader.GetAsync($"/api/counts/differences?branchId={other.Branch.Id}", Ct);
        using var refused = await counter.GetAsync("/api/counts/differences", Ct);

        Assert.Equal([world.Branch.Code], seen.Items.Select(r => r.BranchCode));
        Assert.Equal(HttpStatusCode.Forbidden, theirs.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.DoesNotContain(typeof(CountDifferenceRow).GetProperties(), p => p.Name.Contains("Price", StringComparison.Ordinal) || p.Name.Contains("Cost", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_page_of_fifty_rows_takes_as_many_queries_as_a_page_of_five()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var id = Guid.NewGuid();
            db.CountSessions.Add(new CountSession
            {
                Id = id, CompanyId = Guid.NewGuid(), Code = "SAY-" + Random.Shared.Next(800000, 899999), BranchId = world.Branch.Id,
                BinId = world.Bin("AA01").Id, Status = CountStatus.Approved, ReviewedAt = DateTimeOffset.UtcNow, ReviewedBy = world.AdminId,
            });
            db.CountResults.AddRange(Enumerable.Range(0, 50).Select(i => new CountResult
            {
                SessionId = id, ProductId = i == 0 ? grease.Id : Guid.NewGuid(), ConditionId = world.Unspecified, SystemQuantity = 1, CountedQuantity = i + 2,
            }));
            await db.SaveChangesAsync(Ct);
        }

        async Task<int> CommandsAsync(int take)
        {
            using var counter = new CommandCounter(factory, "InventoryDbContext");
            Assert.Equal(take, (await ReportAsync(world.Admin, $"?branchId={world.Branch.Id}&take={take}")).Items.Count);
            return counter.Count;
        }

        Assert.Equal(await CommandsAsync(5), await CommandsAsync(50));
    }
}
