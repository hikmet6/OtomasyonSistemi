using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Opening many bins from a pasted list: a dry run reports, a real run writes all or nothing.</summary>
public sealed class BinBatchTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_dry_run_reports_every_line_and_writes_nothing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "LISTE-1");
        await CreateBinAsync(admin, branch.Id, "AB01");

        var result = await BatchAsync(admin, branch.Id, ["AA1", "AA2", "AA10", "AB01", "B5", "PALET-1, PALET-10", "aa11", "AA 99"], dryRun: true);

        Assert.False(result.Applied);
        Assert.Equal(0, result.CreatedCount);
        Assert.Equal(
            [(1, "AA1", BinBatchOutcome.Create), (2, "AA2", BinBatchOutcome.Create), (3, "AA10", BinBatchOutcome.Create),
             (4, "AB01", BinBatchOutcome.Exists), (5, "B5", BinBatchOutcome.Create), (6, "PALET-1", BinBatchOutcome.Create),
             (6, "PALET-10", BinBatchOutcome.Create), (7, "AA11", BinBatchOutcome.Create), (8, "AA 99", BinBatchOutcome.Invalid)],
            result.Items.Select(i => (i.Line, i.Code, i.Outcome)));
        Assert.Equal(BinCodeRules.FormatMessage, result.Items.Single(i => i.Outcome == BinBatchOutcome.Invalid).Message);
        Assert.Equal(["AB01"], await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task A_single_invalid_line_keeps_the_whole_list_out()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "LISTE-2");

        var result = await BatchAsync(admin, branch.Id, ["AA1", "AA2", "GELENLER"], dryRun: false);

        Assert.False(result.Applied);
        Assert.Equal(0, result.CreatedCount);
        Assert.Equal(BinBatchOutcome.Invalid, result.Items[2].Outcome);
        Assert.Empty(await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task A_valid_list_is_written_and_existing_codes_are_skipped()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "LISTE-3");
        await CreateBinAsync(admin, branch.Id, "AB01");
        string[] paste = ["AA1", "AA2", "AA10", "AB01", "B5", "PALET-1", "PALET-10", "aa11"];

        var first = await BatchAsync(admin, branch.Id, paste, dryRun: false, note: "ön raf");
        var again = await BatchAsync(admin, branch.Id, paste, dryRun: false);

        Assert.True(first.Applied);
        Assert.Equal(7, first.CreatedCount);
        Assert.Equal(["AA1", "AA2", "AA10", "AA11", "AB01", "B5", "PALET-1", "PALET-10"], await ShelfCodesAsync(admin, branch.Id));
        Assert.Equal("ön raf", (await ListAsync(admin, branch.Id)).Single(b => b.Code == "AA1").Note);
        Assert.True(again.Applied);
        Assert.Equal(0, again.CreatedCount);
        Assert.All(again.Items, i => Assert.Equal(BinBatchOutcome.Exists, i.Outcome));
    }

    [Fact]
    public async Task A_code_written_twice_in_the_list_is_opened_once_with_a_note()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "LISTE-4");

        var result = await BatchAsync(admin, branch.Id, ["AA1", "aa1", "AA2"], dryRun: false);

        Assert.True(result.Applied);
        Assert.Equal(2, result.CreatedCount);
        Assert.Equal(2, result.Items.Count);
        Assert.Contains("2 kez", result.Items[0].Message, StringComparison.Ordinal);
        Assert.Equal(["AA1", "AA2"], await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task More_than_a_thousand_codes_or_no_list_at_all_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "LISTE-5");

        using var tooMany = await admin.PostAsJsonAsync(
            $"/api/branches/{branch.Id}/bins/batch", new BinBatchRequest([.. Enumerable.Range(1, 1001).Select(i => $"R{i}")]), Ct);
        using var empty = await admin.PostAsJsonAsync($"/api/branches/{branch.Id}/bins/batch", new BinBatchRequest([" ", ""]), Ct);
        using var note = await admin.PostAsJsonAsync($"/api/branches/{branch.Id}/bins/batch", new BinBatchRequest(["A1"], new string('x', 101)), Ct);

        await BranchTests.AssertValidationAsync(tooMany, "codes");
        await BranchTests.AssertValidationAsync(empty, "codes");
        await BranchTests.AssertValidationAsync(note, "note");
    }

    [Fact]
    public async Task A_range_the_screen_expands_is_opened_in_one_go()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "LISTE-6");
        Assert.True(BinCodeSeries.TryExpand("GG", 1, 12, 2, out var codes, out _));

        var result = await BatchAsync(admin, branch.Id, codes, dryRun: false);

        Assert.Equal(12, result.CreatedCount);
        Assert.Equal([.. Enumerable.Range(1, 12).Select(i => $"GG{i:00}")], await ShelfCodesAsync(admin, branch.Id));
    }

    [Fact]
    public async Task Two_thousand_bins_open_and_list_quickly()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await CreateBranchAsync(admin, "LISTE-7");

        var watch = Stopwatch.StartNew();
        var check = await BatchAsync(admin, branch.Id, [.. Enumerable.Range(1, 1000).Select(i => $"A{i}")], dryRun: true);
        var checkTime = watch.Elapsed;
        var first = await BatchAsync(admin, branch.Id, [.. Enumerable.Range(1, 1000).Select(i => $"A{i}")], dryRun: false);
        var firstTime = watch.Elapsed - checkTime;
        var second = await BatchAsync(admin, branch.Id, [.. Enumerable.Range(1, 1000).Select(i => $"B{i}")], dryRun: false);
        watch.Restart();
        var listed = await ListAsync(admin, branch.Id);
        var listTime = watch.Elapsed;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"check 1000: {checkTime.TotalMilliseconds:0} ms, open 1000: {firstTime.TotalMilliseconds:0} ms, list 2005: {listTime.TotalMilliseconds:0} ms");

        Assert.Equal(1000, check.Items.Count(i => i.Outcome == BinBatchOutcome.Create));
        Assert.Equal(1000, first.CreatedCount);
        Assert.Equal(1000, second.CreatedCount);
        Assert.Equal(2005, listed.Count);
        Assert.Equal("A1", listed[5].Code);
        Assert.Equal("B1000", listed[^1].Code);
        Assert.True(firstTime < TimeSpan.FromSeconds(10), $"Opening 1000 bins took {firstTime}.");
        Assert.True(listTime < TimeSpan.FromSeconds(5), $"Listing 2005 bins took {listTime}.");
    }

    private static async Task<BinBatchResult> BatchAsync(HttpClient client, Guid branchId, IReadOnlyList<string> codes, bool dryRun, string? note = null)
    {
        using var response = await client.PostAsJsonAsync($"/api/branches/{branchId}/bins/batch", new BinBatchRequest(codes, note, dryRun), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BinBatchResult>(Ct))!;
    }
}
