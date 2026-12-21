using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Putaway;

namespace Otomasyon.Modules.Inventory.Tests.Putaway;

/// <summary>Raflama listesi (T2-02): the suggestion order, what is available and left, the list's state, the batch split.</summary>
public sealed class PutawayRulesTests
{
    private static readonly Guid Company = Guid.Parse("0197a000-0000-7000-8000-000000000001");
    private static readonly Guid Boxed = Guid.Parse("0197a000-0000-7000-8000-0000000000b0");
    private static readonly Guid Open = Guid.Parse("0197a000-0000-7000-8000-0000000000a0");

    private static ShelfHolding Holding(
        string code, decimal quantity, Guid? condition = null, bool active = true, bool locked = false, BinKind kind = BinKind.Shelf, Guid? bin = null) =>
        new(bin ?? Guid.NewGuid(), code, code, kind, active, locked, condition ?? Boxed, quantity);

    [Fact]
    public void The_same_key_of_the_same_company_gives_the_same_list_and_anything_else_another()
    {
        var id = PutawayRules.IdFor(Company, "form-1");

        Assert.Equal(id, PutawayRules.IdFor(Company, "form-1"));
        Assert.NotEqual(id, PutawayRules.IdFor(Company, "form-2"));
        Assert.NotEqual(id, PutawayRules.IdFor(Guid.Parse("0197a000-0000-7000-8000-000000000002"), "form-1"));
        // Another document kind under the same key is another id: a reservation's key never names a list.
        Assert.NotEqual(id, Otomasyon.Modules.Inventory.Operations.ReservationRules.IdFor(Company, "form-1"));
    }

    [Fact]
    public void The_code_is_RL_and_six_digits()
    {
        Assert.Equal("RL-000001", PutawayRules.CodeFor(1));
        Assert.Equal("RL-123456", PutawayRules.CodeFor(123456));
    }

    [Fact]
    public void Shelves_holding_the_same_condition_come_first_then_the_larger_quantity_then_the_shelf_order()
    {
        var openMore = Holding("AA01", 40, Open);
        var boxedLess = Holding("AA09", 2);
        var boxedMore = Holding("BB01", 10);
        var boxedTie = Holding("AA05", 10);

        var order = PutawayRules.Suggestions([openMore, boxedLess, boxedMore, boxedTie], Boxed);

        Assert.Equal(["AA05", "BB01", "AA09", "AA01"], order.Select(o => o.Code));
        Assert.Equal([true, true, true, false], order.Select(o => o.SameCondition));
    }

    [Fact]
    public void A_shelf_with_the_product_in_two_conditions_counts_once_with_its_whole_quantity()
    {
        var bin = Guid.NewGuid();
        var other = Holding("AA02", 5);

        var order = PutawayRules.Suggestions([Holding("AA01", 3, Open, bin: bin), Holding("AA01", 4, bin: bin), other], Boxed);

        Assert.Equal([("AA01", 7m, true), ("AA02", 5m, true)], order.Select(o => (o.Code, o.Quantity, o.SameCondition)));
    }

    [Fact]
    public void Inactive_count_locked_empty_shelves_and_areas_are_never_suggested()
    {
        var order = PutawayRules.Suggestions(
            [
                Holding("AA01", 5, active: false),
                Holding("AA02", 5, locked: true),
                Holding("AA03", 0),
                Holding(BinAreas.IncomingCode, 9, kind: BinKind.Incoming),
                Holding(BinAreas.DamagedCode, 9, kind: BinKind.Damaged),
                Holding("AA04", 1),
            ],
            Boxed);

        Assert.Equal(["AA04"], order.Select(o => o.Code));
        Assert.Empty(PutawayRules.Suggestions([], Boxed));
    }

    [Theory]
    [InlineData(10, 3, 7)]
    [InlineData(10, 10, 0)]
    [InlineData(4, 9, 0)]
    public void What_is_available_is_Gelenler_less_the_open_lists_and_never_below_zero(decimal incoming, decimal inLists, decimal available) =>
        Assert.Equal(available, PutawayRules.Available(incoming, inLists));

    [Theory]
    [InlineData(6, 1, 20, 5)]
    [InlineData(6, 1, 3, 3)]
    [InlineData(2, 5, 9, 0)]
    public void From_a_source_it_is_the_smaller_of_the_source_left_and_all_available(decimal sourced, decimal sourceInLists, decimal all, decimal available) =>
        Assert.Equal(available, PutawayRules.AvailableFromSource(sourced, sourceInLists, all));

    [Theory]
    [InlineData(10, 4, 20, 6)]
    [InlineData(10, 4, 2, 2)]
    [InlineData(10, 12, 5, 0)]
    [InlineData(10, 4, 0, 0)]
    public void What_is_left_shows_no_more_than_Gelenler_holds_and_never_below_zero(decimal planned, decimal shelved, decimal inScope, decimal remaining)
    {
        Assert.Equal(remaining, PutawayRules.Remaining(planned, shelved, inScope));
        Assert.Equal(Math.Max(0, planned - shelved), PutawayRules.Left(planned, shelved));
    }

    [Fact]
    public void A_list_whose_every_line_is_shelved_is_completed()
    {
        var lines = new[] { new PutawayLineState(5, 5, 0), new PutawayLineState(2, 3, 9) };

        Assert.Equal(PutawayCloseKind.Completed, PutawayRules.Evaluate(lines));
    }

    [Fact]
    public void A_list_whose_unshelved_lines_have_nothing_left_in_Gelenler_closes_as_nothing_left()
    {
        var lines = new[] { new PutawayLineState(5, 5, 0), new PutawayLineState(4, 1, 0) };

        Assert.Equal(PutawayCloseKind.NothingLeft, PutawayRules.Evaluate(lines));
    }

    [Fact]
    public void A_list_with_a_line_left_and_goods_in_Gelenler_stays_open()
    {
        Assert.Null(PutawayRules.Evaluate([new PutawayLineState(5, 2, 1), new PutawayLineState(4, 0, 0)]));
        Assert.Null(PutawayRules.Evaluate([new PutawayLineState(5, 0, 5)]));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(PutawayCloseKind.Completed, null)]
    [InlineData(PutawayCloseKind.ByUser, PutawayCloseKind.ByUser)]
    [InlineData(PutawayCloseKind.NothingLeft, PutawayCloseKind.NothingLeft)]
    public void Only_a_completed_list_opens_again_when_its_goods_come_back(PutawayCloseKind? current, PutawayCloseKind? repaired)
    {
        // A shelving reversed: the line is not shelved any more and its goods are back in Gelenler.
        var back = new[] { new PutawayLineState(5, 2, 3) };

        Assert.Equal(repaired, PutawayRules.Repair(current, back));
    }

    [Fact]
    public void An_open_list_is_repaired_to_what_it_is_now()
    {
        Assert.Equal(PutawayCloseKind.Completed, PutawayRules.Repair(null, [new PutawayLineState(5, 5, 0)]));
        Assert.Equal(PutawayCloseKind.NothingLeft, PutawayRules.Repair(null, [new PutawayLineState(5, 1, 0)]));
        Assert.Equal(PutawayCloseKind.NothingLeft, PutawayRules.Repair(PutawayCloseKind.Completed, [new PutawayLineState(5, 1, 0)]));
    }

    [Theory]
    [InlineData(0, 0, ShelvingState.NothingToShelve)]
    [InlineData(10, 4, ShelvingState.Waiting)]
    [InlineData(10, 0, ShelvingState.Shelved)]
    public void A_source_document_is_waiting_while_its_goods_are_in_Gelenler(decimal entered, decimal inIncoming, ShelvingState state) =>
        Assert.Equal(state, PutawayRules.StateOf(entered, inIncoming));

    [Fact]
    public void The_goods_of_a_source_are_taken_by_receipt_date_then_batch()
    {
        var older = new BatchBalance(Guid.Parse("00000000-0000-0000-0000-000000000009"), new DateOnly(2026, 12, 1), 3);
        var sameDayFirst = new BatchBalance(Guid.Parse("00000000-0000-0000-0000-000000000001"), new DateOnly(2026, 12, 5), 2);
        var sameDaySecond = new BatchBalance(Guid.Parse("00000000-0000-0000-0000-000000000002"), new DateOnly(2026, 12, 5), 4);

        var split = PutawayRules.Split([sameDaySecond, older, sameDayFirst], 6);

        Assert.Equal([(older.BatchId, 3m), (sameDayFirst.BatchId, 2m), (sameDaySecond.BatchId, 1m)], split);
    }

    [Fact]
    public void A_split_covers_what_there_is_and_skips_empty_balances()
    {
        var empty = new BatchBalance(Guid.NewGuid(), new DateOnly(2026, 12, 1), 0);
        var some = new BatchBalance(Guid.NewGuid(), new DateOnly(2026, 12, 2), 2);

        Assert.Equal([(some.BatchId, 2m)], PutawayRules.Split([empty, some], 5));
        Assert.Empty(PutawayRules.Split([some], 0));
    }

    [Theory]
    [InlineData(3, 10, 7, null)]
    [InlineData(4, 10, 7, PutawayRules.OverMessage)]
    [InlineData(1, 10, 10, PutawayRules.OverMessage)]
    public void A_shelving_takes_no_more_than_planned_less_shelved(decimal quantity, decimal planned, decimal shelved, string? problem) =>
        Assert.Equal(problem, PutawayRules.CheckShelve(quantity, planned, shelved));
}
