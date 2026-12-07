using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests.Stock;

public sealed class StorageConditionRulesTests
{
    private static readonly StorageConditionInfo Open = new(Guid.NewGuid(), "Açık", 1, false, false, true);
    private static readonly StorageConditionInfo Boxed = new(Guid.NewGuid(), "Kutulu", 6, true, false, true);
    private static readonly StorageConditionInfo Unspecified = new(Guid.NewGuid(), "Belirtilmemiş", 6, false, true, true);
    private static readonly StorageConditionInfo Retired = new(Guid.NewGuid(), "Eski", 3, false, false, false);
    private static readonly IReadOnlyList<StorageConditionInfo> All = [Open, Boxed, Unspecified, Retired];

    [Fact]
    public void The_seed_is_the_seven_conditions_of_the_plan()
    {
        Assert.Equal(
            ["Açık", "Açık Poşetli", "Kendi Poşet (Açık)", "Poşetli", "Kendi Poşet", "Kutulu", "Belirtilmemiş"],
            StorageConditionRules.Seed.Select(s => s.Name));
        Assert.Equal([1, 2, 3, 4, 5, 6, 6], StorageConditionRules.Seed.Select(s => s.Priority));
        Assert.Equal("Kutulu", Assert.Single(StorageConditionRules.Seed, s => s.IsDefault).Name);
        Assert.Equal("Belirtilmemiş", Assert.Single(StorageConditionRules.Seed, s => s.IsUnspecified).Name);
    }

    [Theory]
    [InlineData("", 1, "name")]
    [InlineData("   ", 1, "name")]
    [InlineData("̧́", 1, "name")]
    [InlineData("Açık", 0, "priority")]
    [InlineData("Açık", 100, "priority")]
    public void A_condition_needs_a_name_and_a_priority_from_1_to_99(string name, int priority, string field) =>
        Assert.Equal(field, StorageConditionRules.Check(new SaveStorageConditionRequest(name, priority))?.Field);

    [Fact]
    public void A_name_has_at_most_40_characters()
    {
        Assert.Equal("name", StorageConditionRules.Check(new SaveStorageConditionRequest(new string('a', 41), 1))?.Field);
        Assert.Null(StorageConditionRules.Check(new SaveStorageConditionRequest(new string('a', 40), 99)));
    }

    [Fact]
    public void An_untracked_entry_is_unspecified()
    {
        Assert.Equal(Unspecified.Id, StorageConditionRules.ForEntry(tracks: false, null, All).Id);
        Assert.Equal(Unspecified.Id, StorageConditionRules.ForEntry(tracks: false, Unspecified.Id, All).Id);
        Assert.NotNull(StorageConditionRules.ForEntry(tracks: false, Open.Id, All).Problem);
    }

    [Fact]
    public void A_tracked_entry_takes_the_default_or_an_active_condition()
    {
        Assert.Equal(Boxed.Id, StorageConditionRules.ForEntry(tracks: true, null, All).Id);
        Assert.Equal(Open.Id, StorageConditionRules.ForEntry(tracks: true, Open.Id, All).Id);
        Assert.NotNull(StorageConditionRules.ForEntry(tracks: true, Retired.Id, All).Problem);
        Assert.NotNull(StorageConditionRules.ForEntry(tracks: true, Guid.NewGuid(), All).Problem);
    }

    [Fact]
    public void A_move_keeps_the_condition()
    {
        Assert.Equal(Open.Id, StorageConditionRules.ForMove(Open.Id, null).Id);
        Assert.Equal(Open.Id, StorageConditionRules.ForMove(Open.Id, Open.Id).Id);
        Assert.NotNull(StorageConditionRules.ForMove(Open.Id, Boxed.Id).Problem);
    }

    [Fact]
    public void A_condition_change_needs_another_active_condition_on_a_tracked_product()
    {
        Assert.Equal(Open.Id, StorageConditionRules.ForChange(tracks: true, Boxed.Id, Open.Id, All).Id);
        Assert.NotNull(StorageConditionRules.ForChange(tracks: true, Boxed.Id, null, All).Problem);
        Assert.NotNull(StorageConditionRules.ForChange(tracks: true, Boxed.Id, Boxed.Id, All).Problem);
        Assert.NotNull(StorageConditionRules.ForChange(tracks: true, Boxed.Id, Retired.Id, All).Problem);
        Assert.NotNull(StorageConditionRules.ForChange(tracks: false, Unspecified.Id, Open.Id, All).Problem);
    }

    [Fact]
    public void Goods_back_from_damaged_keep_their_condition_or_take_a_new_one()
    {
        Assert.Equal(Boxed.Id, StorageConditionRules.ForRestore(tracks: true, Boxed.Id, null, All).Id);
        Assert.Equal(Open.Id, StorageConditionRules.ForRestore(tracks: true, Boxed.Id, Open.Id, All).Id);
        Assert.NotNull(StorageConditionRules.ForRestore(tracks: false, Unspecified.Id, Open.Id, All).Problem);
    }
}
