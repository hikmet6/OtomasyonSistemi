using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Tests.Picking;

/// <summary>Bulunamadı işareti (T2-05): its id and whether it is "Eksik" or "Bulunamadı". Pure.</summary>
public sealed class ShelfMissRulesTests
{
    private static readonly Guid Company = Guid.Parse("0197a000-0000-7000-8000-000000000001");

    [Fact]
    public void The_same_key_of_the_same_company_gives_the_same_mark_and_anything_else_another()
    {
        var id = ShelfMissRules.IdFor(Company, "form-1");

        Assert.Equal(id, ShelfMissRules.IdFor(Company, "form-1"));
        Assert.NotEqual(id, ShelfMissRules.IdFor(Company, "form-2"));
        Assert.NotEqual(id, ShelfMissRules.IdFor(Guid.NewGuid(), "form-1"));
        Assert.NotEqual(id, PickRules.IdFor(Company, "form-1"));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.001, true)]
    [InlineData(3, true)]
    public void It_is_short_when_the_line_took_some_from_the_shelf_and_not_found_when_it_took_none(double picked, bool isShort) =>
        Assert.Equal(isShort, ShelfMissRules.IsShort((decimal)picked));

    /// <summary>Stored as numbers: they are never renumbered.</summary>
    [Fact]
    public void The_ways_a_task_closes_keep_their_numbers() =>
        Assert.Equal([(1, "Counted"), (2, "Withdrawn"), (3, "BinClosed")], Enum.GetValues<CountTaskCloseKind>().Select(k => ((int)k, k.ToString())));
}
