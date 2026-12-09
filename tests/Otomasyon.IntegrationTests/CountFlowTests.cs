using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>The pure steps of the counting screens (issue 12): next shelf, starting condition, the local sheet.</summary>
public sealed class CountFlowTests
{
    private static readonly Guid Adet = Guid.NewGuid();
    private static readonly Guid Koli = Guid.NewGuid();

    private static UncountedBin Shelf(string code, string? open = null) => new(Guid.NewGuid(), code, true, null, null, open);

    private static ProductStockForm Card(bool tracks = false) =>
        new(Guid.NewGuid(), "6204", "6204-2RS", true, Adet, "Adet", false, [new ProductFormUnit(Koli, "Koli", 12)], tracks, false);

    [Fact]
    public void The_next_shelf_follows_the_walking_order_and_skips_shelves_under_count()
    {
        UncountedBin[] shelves = [Shelf("AA10"), Shelf("AA2"), Shelf("AA3", "SAY-000004"), Shelf("AA4"), Shelf("AA1")];

        Assert.Equal("AA4", CountFlow.NextShelf(shelves, "AA2")!.Code);
        Assert.Equal("AA4", CountFlow.NextShelf(shelves, "aa3")!.Code);
        Assert.Equal("AA10", CountFlow.NextShelf(shelves, "AA5")!.Code);
        Assert.Equal("AA1", CountFlow.NextShelf(shelves, "AA10")!.Code);
        Assert.Equal("AA1", CountFlow.NextShelf(shelves, null)!.Code);
        Assert.Null(CountFlow.NextShelf([Shelf("AA1"), Shelf("AA2", "SAY-1")], "AA1"));
    }

    [Fact]
    public void A_tracked_line_starts_with_the_default_condition_and_offers_the_active_ones_by_priority()
    {
        var boxed = new StorageConditionInfo(Guid.NewGuid(), "Kutulu", 10, true, false, true);
        var open = new StorageConditionInfo(Guid.NewGuid(), "Açık", 20, false, false, true);
        var old = new StorageConditionInfo(Guid.NewGuid(), "Eski", 5, false, false, false);
        var unspecified = new StorageConditionInfo(Guid.NewGuid(), "Belirtilmemiş", 99, false, true, true);

        Assert.Equal(boxed.Id, CountFlow.DefaultCondition([open, unspecified, boxed, old]));
        Assert.Equal(open.Id, CountFlow.DefaultCondition([unspecified, open]));
        Assert.Equal(["Kutulu", "Açık", "Belirtilmemiş"], CountFlow.Conditions([unspecified, open, old, boxed]).Select(c => c.Name));
    }

    [Fact]
    public void A_quantity_in_another_unit_counts_in_base_units()
    {
        var card = Card();

        Assert.Equal(24m, CountFlow.ToBase(card, 2, Koli));
        Assert.Equal(2m, CountFlow.ToBase(card, 2, Adet));
        Assert.Equal(2m, CountFlow.ToBase(card, 2, null));
        Assert.Equal("Koli", CountFlow.UnitName(card, Koli));
    }

    [Fact]
    public void A_line_is_added_by_Ekle_or_Enter_only_with_a_card_and_a_quantity_above_zero()
    {
        var card = Card();

        Assert.True(CountFlow.CanAdd(card, 3));
        Assert.True(CountFlow.CanAdd(card, 0.5m));
        Assert.False(CountFlow.CanAdd(null, 3));
        Assert.False(CountFlow.CanAdd(card, null));
        Assert.False(CountFlow.CanAdd(card, 0));
        Assert.False(CountFlow.CanAdd(card, -1));
    }

    [Fact]
    public void A_sent_line_is_pending_on_top_until_the_server_holds_it_under_the_same_id()
    {
        var card = Card();
        var sheet = new CountSheet();
        var first = sheet.Add(card, 2, Koli, Guid.NewGuid(), "Kutulu");
        var second = sheet.Add(card, 3, null, null, null);

        Assert.Equal([second.LineId, first.LineId], sheet.Lines.Select(l => l.LineId));
        Assert.All(sheet.Lines, l => Assert.True(l.Pending));
        Assert.Equal(new CountLineInput(first.LineId, card.ProductId, 2, Koli, null), first.Input);
        Assert.Equal(27m, sheet.TotalOf(card.ProductId, null));

        sheet.Load(Detail(Line(first.LineId, card, 24, Koli, 2)));

        Assert.Equal([second.LineId, first.LineId], sheet.Lines.Select(l => l.LineId));
        Assert.Equal([second.LineId], sheet.Unsent.Select(l => l.LineId));
        Assert.Equal((false, 2m, "Koli", 24m), (sheet.Lines[1].Pending, sheet.Lines[1].Quantity, sheet.Lines[1].UnitName, sheet.Lines[1].BaseQuantity));
        Assert.Equal(1, sheet.StoredCount);
    }

    [Fact]
    public void A_refused_line_stays_with_its_message_and_is_not_counted_in_the_total()
    {
        var card = Card();
        var sheet = new CountSheet();
        var line = sheet.Add(card, 1, null, null, null);
        sheet.Add(card, 1, null, null, null);

        sheet.Refused(line.LineId, "Miktar sıfırdan büyük olmalı.");

        Assert.Equal("Miktar sıfırdan büyük olmalı.", sheet.Lines.Single(l => l.LineId == line.LineId).Error);
        Assert.Null(sheet.TotalOf(card.ProductId, null));
        sheet.Drop(line.LineId);
        Assert.Single(sheet.Lines);
    }

    [Fact]
    public void A_line_in_a_unit_this_screen_never_saw_shows_in_base_units()
    {
        var card = Card();
        var sheet = new CountSheet();

        sheet.Load(Detail(Line(Guid.NewGuid(), card, 36, Guid.NewGuid(), 3), Line(Guid.NewGuid(), card, 4, Adet, 4)));

        Assert.Equal([(36m, "Adet"), (4m, "Adet")], sheet.Lines.Select(l => (l.Quantity, l.UnitName)));
    }

    [Fact]
    public void A_condition_is_kept_only_for_a_card_that_tracks_it()
    {
        var condition = Guid.NewGuid();
        var sheet = new CountSheet();

        Assert.Null(sheet.Add(Card(), 1, null, condition, "Kutulu").Input!.ConditionId);
        Assert.Equal(condition, sheet.Add(Card(tracks: true), 1, null, condition, "Kutulu").Input!.ConditionId);
    }

    [Fact]
    public void An_older_answer_arriving_last_does_not_hide_a_line_a_newer_answer_showed()
    {
        // Review 12, platform I1: A is sent, then B; B's answer [A, B] comes first, A's older [A] after it.
        var card = Card();
        var sheet = new CountSheet();
        var a = sheet.Add(card, 1, null, null, null);
        var aTurn = sheet.Begin();
        var b = sheet.Add(card, 2, null, null, null);
        var bTurn = sheet.Begin();

        Assert.True(sheet.Load(Detail(Line(b.LineId, card, 2, Adet, 2), Line(a.LineId, card, 1, Adet, 1)), bTurn));
        Assert.False(sheet.Load(Detail(Line(a.LineId, card, 1, Adet, 1)), aTurn));

        Assert.Equal([b.LineId, a.LineId], sheet.Lines.Select(l => l.LineId));
        Assert.Equal(2, sheet.StoredCount);
        Assert.Empty(sheet.Unsent);
    }

    [Fact]
    public void A_line_its_own_answer_confirmed_stays_when_a_newer_answer_read_before_it_was_written()
    {
        // A's answer [A] comes first; B's newer answer [B] was read before A's line was written.
        var card = Card();
        var sheet = new CountSheet();
        var a = sheet.Add(card, 1, null, null, null);
        var aTurn = sheet.Begin();
        var b = sheet.Add(card, 2, null, null, null);
        var bTurn = sheet.Begin();

        Assert.False(sheet.Load(Detail(Line(a.LineId, card, 1, Adet, 1)), aTurn));
        Assert.Equal([b.LineId, a.LineId], sheet.Lines.Select(l => l.LineId));
        Assert.Equal([b.LineId], sheet.Unsent.Select(l => l.LineId));

        Assert.True(sheet.Load(Detail(Line(b.LineId, card, 2, Adet, 2)), bTurn));
        Assert.Equal(2, sheet.StoredCount);
        Assert.Empty(sheet.Unsent);

        // A read started after both answers is the truth: a line it does not hold is gone (deleted meanwhile).
        Assert.True(sheet.Load(Detail(Line(b.LineId, card, 2, Adet, 2)), sheet.Begin()));
        Assert.Equal([b.LineId], sheet.Lines.Select(l => l.LineId));
    }

    [Fact]
    public void A_cleared_sheet_shows_nothing_of_the_count_before_it()
    {
        // Review 12, platform M2: moving to another count starts an empty sheet; answers for the old count are dropped.
        var card = Card();
        var sheet = new CountSheet();
        var refused = sheet.Add(card, 2.5m, null, null, null);
        sheet.Refused(refused.LineId, "Adet kesirli olamaz.");
        var late = sheet.Add(card, 1, null, null, null);
        var lateTurn = sheet.Begin();

        sheet.Clear();
        Assert.False(sheet.Load(Detail(Line(late.LineId, card, 1, Adet, 1)), lateTurn));

        Assert.Empty(sheet.Lines);
        Assert.Equal(0, sheet.StoredCount);
    }

    private static CountLineInfo Line(Guid id, ProductStockForm card, decimal quantity, Guid unit, decimal entered) =>
        new(id, card.ProductId, card.InternalCode, card.Designation, Guid.NewGuid(), "Belirtilmemiş", quantity, Adet, "Adet", unit, entered);

    private static CountDetail Detail(params CountLineInfo[] lines) => new(
        new CountListItem(Guid.NewGuid(), "SAY-1", Guid.NewGuid(), "DEPO1", Guid.NewGuid(), "AA01", CountStatus.Counting, DateTimeOffset.UtcNow, null, null, lines.Length, false, null),
        null, lines);
}
