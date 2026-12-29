using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using static Otomasyon.IntegrationTests.CountTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-10, K7 to K11: the full count of a location is a numbered document above the counts of its shelves, Gelenler and Hasarlı. It
/// locks nothing and writes no stock; where each place stands is read from its counts, and what nobody counted is recorded as that.
/// </summary>
public sealed class CountRoundTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 15;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<StockWorld> WorldAsync(params string[] shelves) => StockWorld.CreateAsync(factory, true, shelves);

    private static int NumberOf(CountRoundDetail round) => int.Parse(round.Header.Code[3..], null);

    private static (int Finished, int Places) Progress(CountRoundDetail round) => (round.Header.FinishedCount, round.Header.PlaceCount);

    [Fact]
    public async Task A_full_count_has_a_number_and_every_shelf_with_Gelenler_and_Hasarli_and_locks_nothing()
    {
        // The empty ones too, in walking order, the areas last; Ayrılanlar, Gidecekler and Yoldaki are not counted.
        var world = await WorldAsync("ZZ10", "ZZ2", "ZZ1");
        var product = await world.GreaseAsync();
        await world.ReceiveAsync(product.Id, "ZZ2", 3);
        using (var passive = await InventoryTestData.PutBinAsync(world.Admin, world.Bin("ZZ1").Id, "ZZ1", null, isActive: false))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        var round = await world.RoundStartedAsync("  Yıl sonu  ");

        Assert.Matches("^TS-\\d{6}$", round.Header.Code);
        Assert.Equal(["ZZ2", "ZZ10", "GELENLER", "HASARLI"], round.Places.Select(p => p.BinCode));
        Assert.Equal([BinKind.Shelf, BinKind.Shelf, BinKind.Incoming, BinKind.Damaged], round.Places.Select(p => p.Kind));
        Assert.All(round.Places, p => Assert.Equal((CountRoundPlaceState.NotCounted, null, null, null), (p.State, p.CounterName, p.CountId, p.CountCode)));
        Assert.Equal((true, (0, 4), "Yıl sonu", world.Branch.Id, world.Branch.Code, true),
            (round.Header.IsOpen, Progress(round), round.Header.Note, round.Header.BranchId, round.Header.BranchCode, round.CanOperate));
        Assert.NotNull(round.Header.StartedByName);
        Assert.Equal(0, await world.InventoryAsync(db => db.Bins.CountAsync(b => b.BranchId == world.Branch.Id && b.CountLockId != null, Ct)));
        // Selling goes on.
        await world.SellAsync(product.Id, "ZZ2", 1, (await world.Admin.CreatePartyAsync(isSupplier: false)).Id);
        Assert.Equal(2, await world.QuantityAsync(product.Id, "ZZ2"));
    }

    /// <summary>F-1: two people, two shelves.</summary>
    [Fact]
    public async Task Two_people_count_two_shelves_and_the_progress_counts_both()
    {
        var world = await WorldAsync("AA01", "AA02", "AA03");
        var product = await world.GreaseAsync();
        await world.ReceiveAsync(product.Id, "AA01", 3);
        await world.ReceiveAsync(product.Id, "AA02", 5);
        var round = await world.RoundStartedAsync();
        var (first, second) = (await world.OperatorAsync(Counter), await world.OperatorAsync(Counter));

        var one = await first.StartedAsync(world.Bin("AA01").Id);
        var two = await second.StartedAsync(world.Bin("AA02").Id);
        var during = await first.RoundAsync(round.Header.Id);
        Assert.Equal((CountRoundPlaceState.Counting, one.Header.Code, one.Header.StartedByName),
            (during.StateOf("AA01"), during.Place("AA01").CountCode, during.Place("AA01").CounterName));
        Assert.Equal((CountRoundPlaceState.Counting, two.Header.Id, two.Header.StartedByName),
            (during.StateOf("AA02"), during.Place("AA02").CountId, during.Place("AA02").CounterName));
        Assert.NotEqual(one.Header.StartedByName, two.Header.StartedByName);
        Assert.Equal((0, 5), Progress(during));

        await first.CountedAsync(one.Header.Id, Pile(product.Id, 3));
        await second.CountedAsync(two.Header.Id, Pile(product.Id, 4));
        Assert.Equal(CountStatus.Approved, (await first.SubmittedAsync(one.Header.Id)).Status);
        Assert.Equal(CountStatus.PendingApproval, (await second.SubmittedAsync(two.Header.Id)).Status);

        var after = await second.RoundAsync(round.Header.Id);
        Assert.Equal((CountRoundPlaceState.Counted, CountRoundPlaceState.Pending, CountRoundPlaceState.NotCounted),
            (after.StateOf("AA01"), after.StateOf("AA02"), after.StateOf("AA03")));
        Assert.Equal((2, 5), Progress(after));
        // F-6: what is not approved writes nothing.
        Assert.Equal(5, await world.QuantityAsync(product.Id, "AA02"));
        Assert.Equal([(2, 5)], (await world.Admin.RoundsAsync($"?branchId={world.Branch.Id}")).Items.Select(r => (r.FinishedCount, r.PlaceCount)));
    }

    /// <summary>F-2: the first takes the shelf; the other may still add lines to the same count.</summary>
    [Fact]
    public async Task Two_people_starting_the_same_shelf_get_one_count()
    {
        var world = await WorldAsync("AA01");
        var product = await world.GreaseAsync();
        var round = await world.RoundStartedAsync();
        var (first, second) = (await world.OperatorAsync(Counter), await world.OperatorAsync(Counter));
        var count = await first.StartedAsync(world.Bin("AA01").Id);

        using var refused = await second.StartCountAsync(world.Bin("AA01").Id);

        Assert.Equal((HttpStatusCode.Conflict, $"Bu raf {count.Header.Code} sayımında."), await RefusedAsync(refused));
        await second.CountedAsync(count.Header.Id, Pile(product.Id, 1));
        var place = (await second.RoundAsync(round.Header.Id)).Place("AA01");
        Assert.Equal((CountRoundPlaceState.Counting, count.Header.Id, count.Header.StartedByName), (place.State, place.CountId, place.CounterName));
    }

    /// <summary>K9: a count belongs to the full count by when it was finished; a cancelled one is none.</summary>
    [Fact]
    public async Task Where_a_place_stands_is_read_from_its_counts_by_when_they_were_finished()
    {
        var world = await WorldAsync("AA01", "AA02", "AA03", "AA04", "AA05", "AA06", "AA07");
        var product = await world.GreaseAsync();
        async Task<CountDetail> WithDifferenceAsync(string shelf) => await world.Admin.FinishedAsync(world.Bin(shelf).Id, Pile(product.Id, 1));
        await world.Admin.FinishedAsync(world.Bin("AA01").Id);
        var old = await WithDifferenceAsync("AA02");
        var started = await world.Admin.StartedAsync(world.Bin("AA03").Id);

        var round = (await world.RoundStartedAsync()).Header.Id;
        await world.Admin.SubmittedAsync(started.Header.Id, confirmEmpty: true);
        var waiting = await WithDifferenceAsync("AA04");
        var counting = await world.Admin.StartedAsync(world.Bin("AA05").Id);
        var given = await world.Admin.StartedAsync(world.Bin("AA06").Id);
        using (var cancelled = await world.Admin.CancelCountAsync(given.Header.Id))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }

        // Counted, and counted once more now: it is being counted.
        await world.Admin.FinishedAsync(world.Bin("AA07").Id);
        var again = await world.Admin.StartedAsync(world.Bin("AA07").Id);

        var shown = await world.Admin.RoundAsync(round);
        Assert.Equal((CountRoundPlaceState.NotCounted, null), (shown.StateOf("AA01"), shown.Place("AA01").CountId));
        Assert.Equal((CountRoundPlaceState.EarlierPending, old.Header.Id), (shown.StateOf("AA02"), shown.Place("AA02").CountId));
        Assert.Equal((CountRoundPlaceState.Counted, started.Header.Id), (shown.StateOf("AA03"), shown.Place("AA03").CountId));
        Assert.Equal((CountRoundPlaceState.Pending, waiting.Header.Id), (shown.StateOf("AA04"), shown.Place("AA04").CountId));
        Assert.Equal((CountRoundPlaceState.Counting, counting.Header.Id), (shown.StateOf("AA05"), shown.Place("AA05").CountId));
        Assert.Equal((CountRoundPlaceState.NotCounted, null), (shown.StateOf("AA06"), shown.Place("AA06").CountId));
        Assert.Equal((CountRoundPlaceState.Counting, again.Header.Id), (shown.StateOf("AA07"), shown.Place("AA07").CountId));
        Assert.Equal((2, 9), Progress(shown));

        // The old one approved is still no count of now: it was finished before.
        await world.Admin.ApprovedAsItStandsAsync(old.Header.Id);
        Assert.Equal(CountRoundPlaceState.NotCounted, (await world.Admin.RoundAsync(round)).StateOf("AA02"));
        // Sent back, the place is being counted again, and finished again it is one of now.
        using (var back = await world.Admin.ReturnCountAsync(waiting.Header.Id, "tekrar"))
        {
            Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        }

        Assert.Equal(CountRoundPlaceState.Counting, (await world.Admin.RoundAsync(round)).StateOf("AA04"));
    }

    /// <summary>A count finished and cancelled counted nothing, and a shelf counted twice is the later count's, then and when it is over.</summary>
    [Fact]
    public async Task A_finished_count_that_was_cancelled_counts_for_nothing_and_of_two_the_later_one_does()
    {
        var world = await WorldAsync("ZZ10", "ZZ2");
        var product = await world.GreaseAsync();
        var round = (await world.RoundStartedAsync()).Header.Id;
        var given = await world.Admin.FinishedAsync(world.Bin("ZZ10").Id, Pile(product.Id, 1));
        using (var cancelled = await world.Admin.CancelCountAsync(given.Header.Id))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }

        await world.Admin.FinishedAsync(world.Bin("ZZ2").Id);
        var later = await world.Admin.FinishedAsync(world.Bin("ZZ2").Id);

        // The natural order of the shelves in both, though an ended one has only their codes.
        foreach (var shown in new[] { await world.Admin.RoundAsync(round), await world.RoundClosedAsync(round) })
        {
            Assert.Equal(["ZZ2", "ZZ10", "GELENLER", "HASARLI"], shown.Places.Select(p => p.BinCode));
            Assert.Equal((CountRoundPlaceState.Counted, later.Header.Id), (shown.StateOf("ZZ2"), shown.Place("ZZ2").CountId));
            Assert.Equal((CountRoundPlaceState.NotCounted, null), (shown.StateOf("ZZ10"), shown.Place("ZZ10").CountId));
            Assert.Equal((1, 4), Progress(shown));
        }
    }

    /// <summary>A passive shelf is in it for a count of now alone: not for one finished before, whenever approved, nor for a cancelled one.</summary>
    [Fact]
    public async Task A_passive_shelf_counted_before_or_in_vain_does_not_come_back()
    {
        var world = await WorldAsync("AA01", "AA02", "AA03", "AA04");
        var product = await world.GreaseAsync();
        await world.ReceiveAsync(product.Id, "AA02", 1);
        await world.Admin.FinishedAsync(world.Bin("AA01").Id);
        var old = await world.Admin.FinishedAsync(world.Bin("AA02").Id);
        var round = (await world.RoundStartedAsync()).Header.Id;
        await world.Admin.ApprovedAsItStandsAsync(old.Header.Id);
        var given = await world.Admin.FinishedAsync(world.Bin("AA03").Id, Pile(product.Id, 1));
        using (var cancelled = await world.Admin.CancelCountAsync(given.Header.Id))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }

        foreach (var code in new[] { "AA01", "AA02", "AA03" })
        {
            using var passive = await InventoryTestData.PutBinAsync(world.Admin, world.Bin(code).Id, code, null, isActive: false);
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        Assert.Equal(["AA04", "GELENLER", "HASARLI"], (await world.Admin.RoundAsync(round)).Places.Select(p => p.BinCode));
    }

    [Fact]
    public async Task Gelenler_and_Hasarli_are_places_like_the_shelves()
    {
        var world = await WorldAsync("AA01");
        var round = (await world.RoundStartedAsync()).Header.Id;

        var incoming = await world.Admin.FinishedAsync(world.Area(BinKind.Incoming).Id);
        var damaged = await world.Admin.StartedAsync(world.Area(BinKind.Damaged).Id);

        var shown = await world.Admin.RoundAsync(round);
        Assert.Equal((CountRoundPlaceState.Counted, incoming.Header.Id), (shown.StateOf("GELENLER"), shown.Place("GELENLER").CountId));
        Assert.Equal((CountRoundPlaceState.Counting, damaged.Header.Id), (shown.StateOf("HASARLI"), shown.Place("HASARLI").CountId));
    }

    /// <summary>F-7.</summary>
    [Fact]
    public async Task A_shelf_opened_meanwhile_comes_in_and_a_passive_one_goes_out_unless_it_was_counted()
    {
        var world = await WorldAsync("AA01", "AA02", "AA04");
        var round = (await world.RoundStartedAsync()).Header.Id;
        await world.Admin.FinishedAsync(world.Bin("AA02").Id);

        await InventoryTestData.CreateBinAsync(world.Admin, world.Branch.Id, "AA03");
        foreach (var code in new[] { "AA01", "AA02" })
        {
            using var passive = await InventoryTestData.PutBinAsync(world.Admin, world.Bin(code).Id, code, null, isActive: false);
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        var shown = await world.Admin.RoundAsync(round);
        Assert.Equal(["AA02", "AA03", "AA04", "GELENLER", "HASARLI"], shown.Places.Select(p => p.BinCode));
        Assert.Equal(CountRoundPlaceState.Counted, shown.StateOf("AA02"));
        Assert.Equal((1, 5), Progress(shown));
    }

    /// <summary>F-4: the places nobody counted are named by number, keep their stock, and are recorded as not counted.</summary>
    [Fact]
    public async Task Ended_with_places_not_counted_it_asks_first_and_changes_no_stock()
    {
        var world = await WorldAsync("AA01", "AA02", "AA03");
        var product = await world.GreaseAsync();
        await world.ReceiveAsync(product.Id, "AA01", 3);
        await world.ReceiveAsync(product.Id, "AA02", 7);
        var round = (await world.RoundStartedAsync()).Header.Id;
        var counted = await world.Admin.FinishedAsync(world.Bin("AA01").Id, Pile(product.Id, 3));
        async Task<(int, decimal, decimal)> StockAsync() => (
            await world.InventoryAsync(db => db.StockMovements.CountAsync(m => m.BranchId == world.Branch.Id, Ct)),
            await world.QuantityAsync(product.Id, "AA01"), await world.QuantityAsync(product.Id, "AA02"));
        var before = await StockAsync();

        using (var asked = await world.Admin.CloseRoundAsync(round))
        {
            Assert.Equal(("confirmUncounted", "4 yer sayılmadı; stokları olduğu gibi kalır. Bitirmek için onaylayın."), await StockOperationTestData.FieldErrorAsync(asked));
        }

        Assert.True((await world.Admin.RoundAsync(round)).Header.IsOpen);
        var ended = await world.RoundClosedAsync(round);

        Assert.Equal((false, (1, 5)), (ended.Header.IsOpen, Progress(ended)));
        Assert.NotNull(ended.Header.ClosedByName);
        Assert.Equal(before, await StockAsync());
        Assert.Equal(["AA01", "AA02", "AA03", "GELENLER", "HASARLI"], ended.Places.Select(p => p.BinCode));
        Assert.Equal([BinKind.Shelf, BinKind.Shelf, BinKind.Shelf, BinKind.Incoming, BinKind.Damaged], ended.Places.Select(p => p.Kind));
        Assert.Equal((CountRoundPlaceState.Counted, counted.Header.Id, counted.Header.Code, counted.Header.StartedByName),
            (ended.StateOf("AA01"), ended.Place("AA01").CountId, ended.Place("AA01").CountCode, ended.Place("AA01").CounterName));
        Assert.All(ended.Places.Skip(1), p => Assert.Equal((CountRoundPlaceState.NotCounted, null, null), (p.State, p.CountId, p.CountCode)));
        Assert.Equal((5, 1), await world.InventoryAsync(async db => (
            await db.CountRoundShelves.CountAsync(s => s.RoundId == round, Ct), await db.CountRoundShelves.CountAsync(s => s.RoundId == round && s.CountId != null, Ct))));
        // Ended again, it is answered as it is.
        var again = await world.RoundClosedAsync(round, confirmUncounted: null);
        Assert.Equal((ended.Header.ClosedAt, 5), (again.Header.ClosedAt, again.Places.Count));
    }

    /// <summary>
    /// Review of 10b, M1: what was confirmed is the number the user was shown. More places than that by the time it ends were never
    /// asked about.
    /// </summary>
    [Fact]
    public async Task More_places_not_counted_than_the_user_was_shown_are_asked_about_again()
    {
        var world = await WorldAsync("AA01", "AA02");
        var round = (await world.RoundStartedAsync()).Header.Id;
        await InventoryTestData.CreateBinAsync(world.Admin, world.Branch.Id, "AA03");
        await InventoryTestData.CreateBinAsync(world.Admin, world.Branch.Id, "AA04");

        foreach (var shown in new int?[] { null, 0, 4, 5 })
        {
            using var asked = await world.Admin.CloseRoundAsync(round, shown);
            Assert.Equal(("confirmUncounted", CountRoundTexts.Uncounted(6)), await StockOperationTestData.FieldErrorAsync(asked));
        }

        Assert.True((await world.Admin.RoundAsync(round)).Header.IsOpen);
        // Fewer than shown is what the user agreed to, and less.
        await world.Admin.FinishedAsync(world.Bin("AA01").Id);
        Assert.Equal((1, 6), Progress(await world.RoundClosedAsync(round, 6)));

        var second = (await world.RoundStartedAsync()).Header.Id;
        Assert.Equal((0, 6), Progress(await world.RoundClosedAsync(second, 6)));
    }

    /// <summary>F-5: a waiting one keeps the shelf locked, and one that is being counted would be left out.</summary>
    [Fact]
    public async Task It_does_not_end_while_a_count_of_the_location_is_open()
    {
        var world = await WorldAsync("AA01", "AA02", "AA03");
        var other = await WorldAsync("AA01");
        var product = await world.GreaseAsync();
        var old = await world.Admin.FinishedAsync(world.Bin("AA03").Id, Pile(product.Id, 1));
        var round = (await world.RoundStartedAsync()).Header.Id;
        var counting = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        var waiting = await world.Admin.FinishedAsync(world.Bin("AA02").Id, Pile(product.Id, 1));
        await other.Admin.StartedAsync(other.Bin("AA01").Id);
        async Task RefusedWithAsync(int open)
        {
            using var response = await world.Admin.CloseRoundAsync(round, confirmUncounted: 9);
            Assert.Equal((HttpStatusCode.Conflict, $"{open} sayım açık ya da onay bekliyor. Sayılıyor ve Onay bekliyor süzgeçlerine bakın."), await RefusedAsync(response));
        }

        await RefusedWithAsync(3);
        await world.Admin.SubmittedAsync(counting.Header.Id, confirmEmpty: true);
        await RefusedWithAsync(2);
        await world.Admin.ApprovedAsItStandsAsync(waiting.Header.Id);
        await RefusedWithAsync(1);
        await world.Admin.ApprovedAsItStandsAsync(old.Header.Id);

        Assert.Equal((2, 5), Progress(await world.RoundClosedAsync(round)));
    }

    /// <summary>K11: what happens to the shelves later changes nothing of an ended full count, and it holds on to none of them.</summary>
    [Fact]
    public async Task An_ended_full_count_stays_as_it_was_when_its_shelves_change()
    {
        var world = await WorldAsync("AA01", "AA02", "AA03");
        var product = await world.GreaseAsync();
        var round = (await world.RoundStartedAsync()).Header.Id;
        await world.Admin.FinishedAsync(world.Bin("AA01").Id);
        await world.RoundClosedAsync(round);

        using (var renamed = await InventoryTestData.PutBinAsync(world.Admin, world.Bin("AA01").Id, "ZZ99", null, isActive: true))
        using (var deleted = await world.Admin.DeleteAsync($"/api/bins/{world.Bin("AA02").Id}", Ct))
        {
            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.NoContent), (renamed.StatusCode, deleted.StatusCode));
        }

        await InventoryTestData.CreateBinAsync(world.Admin, world.Branch.Id, "AA04");
        await world.Admin.FinishedAsync(world.Bin("AA03").Id, Pile(product.Id, 1));

        var shown = await world.Admin.RoundAsync(round);
        Assert.Equal(["AA01", "AA02", "AA03", "GELENLER", "HASARLI"], shown.Places.Select(p => p.BinCode));
        Assert.Equal([CountRoundPlaceState.Counted, .. Enumerable.Repeat(CountRoundPlaceState.NotCounted, 4)], shown.Places.Select(p => p.State));
        Assert.Equal((1, 5), Progress(shown));
        Assert.Equal([(1, 5)], (await world.Admin.RoundsAsync($"?branchId={world.Branch.Id}")).Items.Select(r => (r.FinishedCount, r.PlaceCount)));
    }

    /// <summary>F-18: one at a time in a location; a refused one takes no number.</summary>
    [Fact]
    public async Task A_second_one_is_refused_while_one_is_open_and_takes_no_number()
    {
        var world = await WorldAsync("AA01");
        var other = await WorldAsync("AA01");
        var first = await world.RoundStartedAsync();

        using (var refused = await world.Admin.StartRoundAsync(world.Branch.Id))
        {
            Assert.Equal((HttpStatusCode.Conflict, $"Bu lokasyonda {first.Header.Code} tam sayımı sürüyor; önce onu bitirin."), await RefusedAsync(refused));
        }

        // Another location has its own.
        var elsewhere = await other.RoundStartedAsync();
        Assert.Equal((1, 1), ((await world.Admin.CountSummaryAsync(world.Branch.Id)).OpenRounds, (await other.Admin.CountSummaryAsync(other.Branch.Id)).OpenRounds));
        var stranger = await other.OperatorAsync(Counter);
        Assert.Equal(1, (await stranger.CountSummaryAsync()).OpenRounds); // of the locations the user may see
        await world.RoundClosedAsync(first.Header.Id);
        Assert.Equal(0, (await world.Admin.CountSummaryAsync(world.Branch.Id)).OpenRounds);
        var next = await world.RoundStartedAsync();
        Assert.Equal((NumberOf(first) + 1, NumberOf(first) + 2), (NumberOf(elsewhere), NumberOf(next)));
    }

    [Fact]
    public async Task Two_devices_starting_one_at_the_same_moment_begin_one()
    {
        var world = await WorldAsync("AA01");
        using var deadlocks = await DeadlockWatch.StartAsync(world);
        int? last = null;
        for (var i = 0; i < Rounds; i++)
        {
            var answers = await Task.WhenAll(world.Admin.StartRoundAsync(world.Branch.Id), world.Admin.StartRoundAsync(world.Branch.Id));

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
            var begun = await ReadAsync<CountRoundDetail>(answers.Single(a => a.StatusCode == HttpStatusCode.Created));
            Assert.Equal(
                $"Bu lokasyonda {begun.Header.Code} tam sayımı sürüyor; önce onu bitirin.", (await RefusedAsync(answers.Single(a => a.StatusCode == HttpStatusCode.Conflict))).Title);
            // The one that lost took no number.
            Assert.Equal(last + 1 ?? NumberOf(begun), NumberOf(begun));
            last = NumberOf(begun);
            await world.RoundClosedAsync(begun.Header.Id);
            Array.ForEach(answers, a => a.Dispose());
        }

        Assert.Empty(deadlocks.Lost);
    }

    [Fact]
    public async Task The_database_itself_keeps_one_open_in_a_location()
    {
        var world = await WorldAsync("AA01");
        var round = (await world.RoundStartedAsync()).Header.Id;
        var insert = $"INSERT INTO inventory.CountRounds (Id, CompanyId, Code, BranchId, CreatedAt) SELECT NEWID(), CompanyId, LEFT(CONVERT(nvarchar(36), NEWID()), 20), BranchId, CreatedAt FROM inventory.CountRounds WHERE Id = '{round}'; SELECT 1";

        var refused = await Assert.ThrowsAsync<SqlException>(() => world.CountAsync(insert));
        Assert.Contains("IX_CountRounds_OpenBranch", refused.Message, StringComparison.Ordinal);

        await world.RoundClosedAsync(round);
        Assert.Equal(1, await world.CountAsync(insert));
    }

    /// <summary>A count begun under the same key is another thing: the ids are made from the key and the kind of form.</summary>
    [Fact]
    public async Task A_count_under_the_same_key_has_another_id()
    {
        var world = await WorldAsync("AA01");
        var key = Key;
        using var made = await world.Admin.StartRoundAsync(world.Branch.Id, key);

        Assert.NotEqual((await ReadAsync<CountRoundDetail>(made)).Header.Id, (await world.Admin.StartedAsync(world.Bin("AA01").Id, key)).Header.Id);
    }

    [Fact]
    public async Task The_same_form_sent_again_is_answered_with_the_one_it_began()
    {
        var world = await WorldAsync("AA01");
        var other = await WorldAsync("AA01");
        var key = Key;

        using var made = await world.Admin.StartRoundAsync(world.Branch.Id, key);
        using var again = await world.Admin.StartRoundAsync(world.Branch.Id, key);
        using var reused = await world.Admin.StartRoundAsync(other.Branch.Id, key);

        var (first, second) = (await ReadAsync<CountRoundDetail>(made), await ReadAsync<CountRoundDetail>(again));
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (made.StatusCode, again.StatusCode));
        Assert.Equal((first.Header.Id, first.Header.Code), (second.Header.Id, second.Header.Code));
        Assert.Equal((HttpStatusCode.Conflict, "Bu işlem anahtarı başka bir işlem için kullanıldı."), await RefusedAsync(reused));

        // Also when it is over by then: no new one begins behind the user's back.
        await world.RoundClosedAsync(first.Header.Id);
        using var late = await world.Admin.StartRoundAsync(world.Branch.Id, key);
        Assert.Equal((HttpStatusCode.OK, false), (late.StatusCode, (await ReadAsync<CountRoundDetail>(late)).Header.IsOpen));
    }

    [Fact]
    public async Task The_same_form_sent_twice_at_once_begins_one()
    {
        var world = await WorldAsync("AA01");
        for (var i = 0; i < Rounds; i++)
        {
            var key = Key;
            var answers = await Task.WhenAll(world.Admin.StartRoundAsync(world.Branch.Id, key), world.Admin.StartRoundAsync(world.Branch.Id, key));

            var rounds = await Task.WhenAll(answers.Select(ReadAsync<CountRoundDetail>));
            Assert.Single(rounds.Select(r => r.Header.Code).Distinct());
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], answers.Select(a => a.StatusCode).Order());
            await world.RoundClosedAsync(rounds[0].Header.Id);
            Array.ForEach(answers, a => a.Dispose());
        }
    }

    /// <summary>The round's row is held until the end is written, so a second end finds it ended, and writes no rows twice.</summary>
    [Fact]
    public async Task Ended_twice_at_the_same_moment_it_ends_once()
    {
        var world = await WorldAsync("AA01", "AA02");
        for (var i = 0; i < Rounds; i++)
        {
            var round = (await world.RoundStartedAsync()).Header.Id;

            var answers = await Task.WhenAll(world.Admin.CloseRoundAsync(round, 9), world.Admin.CloseRoundAsync(round, 9));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], answers.Select(a => a.StatusCode));
            Assert.Single((await Task.WhenAll(answers.Select(ReadAsync<CountRoundDetail>))).Select(r => r.Header.ClosedAt).Distinct());
            Assert.Equal(4, await world.InventoryAsync(db => db.CountRoundShelves.CountAsync(s => s.RoundId == round, Ct)));
            Array.ForEach(answers, a => a.Dispose());
        }
    }

    [Fact]
    public async Task The_form_names_a_key_and_a_note_that_fits()
    {
        var world = await WorldAsync("AA01");

        using var noKey = await world.Admin.StartRoundAsync(world.Branch.Id, " ");
        using var longKey = await world.Admin.StartRoundAsync(world.Branch.Id, new string('x', 65));
        using var longNote = await world.Admin.StartRoundAsync(world.Branch.Id, note: new string('x', 201));

        Assert.Equal(("idempotencyKey", "İşlem anahtarı gerekli."), await StockOperationTestData.FieldErrorAsync(noKey));
        Assert.Equal("idempotencyKey", (await StockOperationTestData.FieldErrorAsync(longKey)).Field);
        Assert.Equal(("note", "Not en çok 200 karakter olabilir."), await StockOperationTestData.FieldErrorAsync(longNote));
        Assert.Empty((await world.Admin.RoundsAsync($"?branchId={world.Branch.Id}")).Items);
    }

    [Fact]
    public async Task The_list_shows_the_open_one_first_then_the_newest_a_page_at_a_time()
    {
        var world = await WorldAsync("AA01");
        var first = await world.RoundStartedAsync();
        await world.RoundClosedAsync(first.Header.Id);
        var second = await world.RoundStartedAsync();
        await world.RoundClosedAsync(second.Header.Id);
        var open = await world.RoundStartedAsync();
        // An open one stays on top whatever its date.
        await world.InventoryAsync(db => db.CountRounds.Where(r => r.Id == open.Header.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.CreatedAt, r => r.CreatedAt.AddDays(-9)), Ct));
        var at = $"?branchId={world.Branch.Id}";

        Assert.Equal([open.Header.Code, second.Header.Code, first.Header.Code], (await world.Admin.RoundsAsync(at)).Items.Select(r => r.Code));
        var page = await world.Admin.RoundsAsync(at + "&skip=1&take=1");
        Assert.Equal((3, second.Header.Code), (page.Total, Assert.Single(page.Items).Code));
        using var wrong = await world.Admin.GetAsync($"/api/count-rounds{at}&take=201", Ct);
        using var negative = await world.Admin.GetAsync($"/api/count-rounds{at}&skip=-1", Ct);
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (wrong.StatusCode, negative.StatusCode));
    }

    /// <summary>A location may have a few hundred shelves: the number of queries does not grow with them, nor with the counts.</summary>
    [Fact]
    public async Task The_page_and_the_list_read_with_the_same_number_of_queries_whatever_they_hold()
    {
        var small = await WorldAsync("AA01");
        var big = await WorldAsync([.. Enumerable.Range(1, 30).Select(i => $"BB{i:D2}")]);
        var (one, many) = ((await small.RoundStartedAsync()).Header.Id, (await big.RoundStartedAsync()).Header.Id);
        for (var i = 1; i <= 6; i++)
        {
            await big.Admin.FinishedAsync(big.Bin($"BB{i:D2}").Id);
            await big.Admin.StartedAsync(big.Bin($"BB{i + 10:D2}").Id);
        }

        async Task<int> CostAsync(Func<Task> read)
        {
            using var commands = new CommandCounter(factory, nameof(InventoryDbContext));
            await read();
            return commands.Count;
        }

        var (few, lots) = (await CostAsync(() => small.Admin.RoundAsync(one)), await CostAsync(() => big.Admin.RoundAsync(many)));
        Assert.Equal(few, lots);
        Assert.InRange(few, 1, 3);
        var list = $"?branchId={big.Branch.Id}";
        Assert.Equal(
            await CostAsync(() => small.Admin.RoundsAsync($"?branchId={small.Branch.Id}")), await CostAsync(() => big.Admin.RoundsAsync(list)));

        for (var i = 11; i <= 16; i++)
        {
            await big.Admin.SubmittedAsync((await big.Admin.RoundAsync(many)).Place($"BB{i}").CountId!.Value, confirmEmpty: true);
        }

        await small.RoundClosedAsync(one);
        await big.RoundClosedAsync(many);
        Assert.Equal(await CostAsync(() => small.Admin.RoundAsync(one)), await CostAsync(() => big.Admin.RoundAsync(many)));
        // Several open ones in one list are read together.
        await small.RoundStartedAsync();
        var alone = await CostAsync(() => small.Admin.RoundsAsync($"?branchId={small.Branch.Id}"));
        await big.RoundStartedAsync();
        Assert.Equal(alone, await CostAsync(() => small.Admin.RoundsAsync()));
    }

    /// <summary>F-17: who counts sees the full count, but neither begins nor ends it; another location's stays closed.</summary>
    [Fact]
    public async Task Who_may_not_approve_or_does_not_work_there_neither_begins_nor_ends_one()
    {
        var world = await WorldAsync("AA01");
        var free = await WorldAsync("AA01");
        var round = (await world.RoundStartedAsync()).Header.Id;
        var counter = await world.OperatorAsync(Counter);
        var onlyLooks = await world.OperatorAsync(Approver, BranchAccessLevel.View);
        var stranger = await free.OperatorAsync(Approver);
        var nobody = await world.OperatorAsync([InventoryPermissions.CountsPerform]);
        await world.RoundClosedAsync(round);
        var open = (await world.RoundStartedAsync()).Header.Id;

        foreach (var client in new[] { counter, onlyLooks, stranger, nobody })
        {
            using var begun = await client.StartRoundAsync(world.Branch.Id);
            using var ended = await client.CloseRoundAsync(open, confirmUncounted: 9);
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (begun.StatusCode, ended.StatusCode));
        }

        Assert.True((await counter.RoundAsync(open)).CanOperate);
        Assert.False((await onlyLooks.RoundAsync(open)).CanOperate);
        foreach (var client in new[] { stranger, nobody })
        {
            using var hidden = await client.GetAsync($"/api/count-rounds/{open}", Ct);
            using var elsewhere = await client.GetAsync($"/api/count-rounds?branchId={world.Branch.Id}", Ct);
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (hidden.StatusCode, elsewhere.StatusCode));
        }

        Assert.Empty((await stranger.RoundsAsync()).Items);
        using var none = await world.Admin.GetAsync($"/api/count-rounds/{Guid.NewGuid()}", Ct);
        using var noneEnded = await world.Admin.CloseRoundAsync(Guid.NewGuid(), 9);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (none.StatusCode, noneEnded.StatusCode));
        Assert.True((await world.Admin.RoundAsync(open)).Header.IsOpen);
        // Who may approve there begins and ends one.
        var approver = await free.OperatorAsync(Approver);
        using var mine = await approver.StartRoundAsync(free.Branch.Id);
        using var over = await approver.CloseRoundAsync((await ReadAsync<CountRoundDetail>(mine)).Header.Id, 9);
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (mine.StatusCode, over.StatusCode));
    }

    /// <summary>The words of what the counter reads: not a number of goods, nor whether there are any (K9, the blind count).</summary>
    [Fact]
    public async Task What_the_counter_reads_is_the_same_whatever_lies_on_the_shelves()
    {
        var (empty, full) = (await WorldAsync("AA01", "AA02"), await WorldAsync("AA01", "AA02"));
        var product = await full.GreaseAsync();
        await full.ReceiveAsync(product.Id, "AA01", 37);
        await full.ReceiveAsync(product.Id, "GELENLER", 41);
        async Task<string> TextAsync(StockWorld world)
        {
            var id = (await world.RoundStartedAsync()).Header.Id;
            var counter = await world.OperatorAsync(Counter);
            var text = await counter.GetStringAsync($"/api/count-rounds/{id}", Ct) + await counter.GetStringAsync($"/api/count-rounds?branchId={world.Branch.Id}", Ct);
            text = Regex.Replace(text, "[0-9a-f]{8}-[0-9a-f-]{27}|TS-\\d{6}|\\d{4}-\\d\\d-\\d\\dT[^\"]+", "*", RegexOptions.None, TimeSpan.FromSeconds(5));
            return text.Replace(world.Branch.Code, "*", StringComparison.Ordinal);
        }

        Assert.Equal(await TextAsync(empty), await TextAsync(full));
    }

    [Fact]
    public async Task The_migration_goes_back_only_while_there_is_no_full_count()
    {
        await using var own = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "AA01");
        Task<int> TablesAsync() => ReportingModuleTests.ScalarAsync(own, "SELECT COUNT(*) FROM sys.tables WHERE name LIKE 'CountRound%'");
        await TransferTableTests.MigrateAsync(own, "_AddDistributionLists");
        Assert.Equal(0, await TablesAsync());
        await TransferTableTests.MigrateAsync(own, null);
        Assert.Equal(2, await TablesAsync());
        await world.RoundStartedAsync();

        var refused = await Assert.ThrowsAsync<SqlException>(() => TransferTableTests.MigrateAsync(own, "_AddDistributionLists"));

        Assert.Equal((50009, 2), (refused.Number, await TablesAsync()));
    }

    /// <summary>The oldest may be cleared away (issue 14): its rows go with it, the counts stay.</summary>
    [Fact]
    public async Task Deleted_in_the_database_it_takes_its_rows_and_no_count_with_it()
    {
        var world = await WorldAsync("AA01");
        var round = await world.RoundStartedAsync();
        var count = await world.Admin.FinishedAsync(world.Bin("AA01").Id);
        await world.RoundClosedAsync(round.Header.Id);

        await world.CountAsync($"DELETE FROM inventory.CountRounds WHERE Id = '{round.Header.Id}'; SELECT 1");

        Assert.Equal(0, await world.CountAsync($"SELECT COUNT(*) FROM inventory.CountRoundShelves WHERE RoundId = '{round.Header.Id}'"));
        Assert.Equal(CountStatus.Approved, (await world.Admin.CountAsync(count.Header.Id)).Header.Status);
        Assert.Equal(NumberOf(round) + 1, NumberOf(await world.RoundStartedAsync()));
    }
}
