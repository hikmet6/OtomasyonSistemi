using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Tests.Picking;

/// <summary>Toplama listesi (T2-04): its id and code, the lines it plans, what a line has left and when the list closes. Pure.</summary>
public sealed class PickRulesTests
{
    private static readonly Guid Company = Guid.Parse("0197a000-0000-7000-8000-000000000001");
    private static readonly Guid Bearing = Guid.Parse("0197a000-0000-7000-8000-0000000000b0");
    private static readonly Guid Belt = Guid.Parse("0197a000-0000-7000-8000-0000000000b1");
    private static readonly Guid Boxed = Guid.NewGuid();
    private static readonly Guid Open = Guid.NewGuid();

    private static PickSpot Spot(string code, decimal take, Guid? condition = null, Guid? bin = null, Guid? batch = null) =>
        new(bin ?? Guid.NewGuid(), code, batch ?? Guid.NewGuid(), condition ?? Boxed, take);

    [Fact]
    public void The_same_key_of_the_same_company_gives_the_same_list_and_anything_else_another()
    {
        var id = PickRules.IdFor(Company, "form-1");

        Assert.Equal(id, PickRules.IdFor(Company, "form-1"));
        Assert.NotEqual(id, PickRules.IdFor(Company, "form-2"));
        Assert.NotEqual(id, PickRules.IdFor(Guid.NewGuid(), "form-1"));
        Assert.NotEqual(id, Otomasyon.Modules.Inventory.Putaway.PutawayRules.IdFor(Company, "form-1"));
        Assert.NotEqual(id, Otomasyon.Modules.Inventory.Operations.ReservationRules.IdFor(Company, "form-1"));
    }

    [Theory]
    [InlineData(1, "TL-000001")]
    [InlineData(123456, "TL-123456")]
    [InlineData(1234567, "TL-1234567")]
    public void The_code_is_TL_and_six_digits(long number, string code) => Assert.Equal(code, PickRules.CodeFor(number));

    [Fact]
    public void The_plan_has_one_line_per_shelf_batch_and_condition_in_shelf_order()
    {
        var bin = Guid.NewGuid();
        var (early, late) = (Guid.NewGuid(), Guid.NewGuid());

        var lines = PickRules.Plan(
        [
            new PickWant(Bearing, 7, [Spot("BB01", 2), Spot("AA10", 3, bin: bin, batch: early), Spot("AA10", 2, bin: bin, batch: late)], Boxed),
            new PickWant(Belt, 1, [Spot("AA02", 1)], Boxed),
        ]);

        Assert.Equal([("AA02", Belt, 1m), ("AA10", Bearing, 3m), ("AA10", Bearing, 2m), ("BB01", Bearing, 2m)],
            lines.Select(l => (l.BinSortKey!, l.ProductId, l.Quantity)));
        Assert.Equal([early, late], lines.Where(l => l.BinId == bin).Select(l => l.BatchId!.Value));
    }

    [Fact]
    public void What_no_shelf_covers_is_a_line_without_a_shelf_at_the_end()
    {
        var lines = PickRules.Plan([new PickWant(Bearing, 5, [Spot("AA01", 2)], Open), new PickWant(Belt, 4, [], Boxed)]);

        Assert.Equal([(Bearing, 2m, false), (Bearing, 3m, true), (Belt, 4m, true)], lines.Select(l => (l.ProductId, l.Quantity, l.BinId is null)));
        Assert.All(lines.Where(l => l.BinId is null), l => Assert.Null(l.BatchId));
        Assert.Equal(Open, lines[1].ConditionId);
    }

    [Fact]
    public void The_same_spot_suggested_twice_is_one_line()
    {
        var (bin, batch) = (Guid.NewGuid(), Guid.NewGuid());

        var line = Assert.Single(PickRules.Plan([new PickWant(Bearing, 3, [Spot("AA01", 1, bin: bin, batch: batch), Spot("AA01", 2, bin: bin, batch: batch)], Boxed)]));

        Assert.Equal(3m, line.Quantity);
    }

    [Theory]
    [InlineData(5, 0, 9, 5)]
    [InlineData(5, 3, 9, 2)]
    [InlineData(5, 3, 1, 1)] // The order was lowered.
    [InlineData(5, 6, 9, 0)]
    [InlineData(5, 0, 0, 0)]
    public void A_line_has_left_what_was_planned_but_no_more_than_the_order_takes(int planned, int picked, int takeable, int remaining) =>
        Assert.Equal(remaining, PickRules.Remaining(planned, picked, takeable));

    [Fact]
    public void Picking_is_held_to_the_plan_of_the_line()
    {
        Assert.Null(PickRules.CheckPick(2, planned: 5, picked: 3));
        Assert.Equal(PickRules.OverMessage, PickRules.CheckPick(3, planned: 5, picked: 3));
        Assert.Equal(PickRules.PickedMessage, PickRules.CheckPick(1, planned: 5, picked: 5));
    }

    [Fact]
    public void A_list_completes_when_every_line_is_picked()
    {
        Assert.Equal(PickCloseKind.Completed, PickRules.Evaluate([new(5, 5, 0), new(2, 2, 0)], sourceOpen: true));
        Assert.Equal(PickCloseKind.Completed, PickRules.Evaluate([new(5, 5, 0)], sourceOpen: false));
        Assert.Null(PickRules.Evaluate([new(5, 5, 1), new(2, 1, 1)], sourceOpen: true));
    }

    [Fact]
    public void A_list_is_done_when_its_source_closed_or_takes_nothing_more()
    {
        Assert.Equal(PickCloseKind.SourceDone, PickRules.Evaluate([new(5, 0, 5)], sourceOpen: false));
        Assert.Equal(PickCloseKind.SourceDone, PickRules.Evaluate([new(5, 2, 0), new(3, 3, 4)], sourceOpen: true));
        Assert.Null(PickRules.Evaluate([new(5, 2, 0), new(3, 1, 4)], sourceOpen: true));
    }

    [Fact]
    public void Reading_closes_a_finished_list_and_opens_a_completed_one_whose_picking_was_undone()
    {
        PickLineState[] half = [new(5, 2, 3)];
        PickLineState[] all = [new(5, 5, 0)];

        Assert.Equal(PickCloseKind.Completed, PickRules.Repair(null, all, sourceOpen: true, pickUndone: false));
        Assert.Null(PickRules.Repair(PickCloseKind.Completed, half, sourceOpen: true, pickUndone: false));
        Assert.Equal(PickCloseKind.Completed, PickRules.Repair(PickCloseKind.Completed, all, sourceOpen: false, pickUndone: false));
    }

    [Fact]
    public void A_list_its_source_ended_opens_only_when_a_picking_of_it_is_undone_and_one_closed_by_hand_never()
    {
        PickLineState[] half = [new(5, 2, 3)];

        Assert.Equal(PickCloseKind.SourceDone, PickRules.Repair(PickCloseKind.SourceDone, half, sourceOpen: true, pickUndone: false));
        Assert.Null(PickRules.Repair(PickCloseKind.SourceDone, half, sourceOpen: true, pickUndone: true));
        Assert.Equal(PickCloseKind.SourceDone, PickRules.Repair(PickCloseKind.SourceDone, half, sourceOpen: false, pickUndone: true));
        Assert.Equal(PickCloseKind.Manual, PickRules.Repair(PickCloseKind.Manual, half, sourceOpen: true, pickUndone: true));
    }

    [Fact]
    public void The_stored_numbers_never_change()
    {
        Assert.Equal((1, 2, 3), ((int)PickCloseKind.Completed, (int)PickCloseKind.Manual, (int)PickCloseKind.SourceDone));
        Assert.Equal(19, (int)MovementKind.Pick);
    }
}
