using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>The equivalence key (Eşdeğerlik Anahtarı): the canonical base code and the sorted classes of the determining affixes.</summary>
public sealed class EquivalenceKeyTests
{
    [Fact]
    public void The_classes_are_deduplicated_and_sorted() =>
        Assert.Equal("6204|C3+KAPAK-2", EquivalenceKeyBuilder.Build("6204", ["KAPAK-2", "C3", "KAPAK-2"]));

    [Fact]
    public void A_code_without_determining_affixes_has_an_empty_class_part() =>
        Assert.Equal("61806|", EquivalenceKeyBuilder.Build("61806", []));

    [Fact]
    public void A_key_reads_back_into_its_base_code_and_classes()
    {
        Assert.True(EquivalenceKeyBuilder.TryRead("6204|C3+KAPAK-2", out var baseCode, out var classes));
        Assert.Equal("6204", baseCode);
        Assert.Equal(["C3", "KAPAK-2"], classes);

        Assert.True(EquivalenceKeyBuilder.TryRead("61806|", out baseCode, out classes));
        Assert.Equal("61806", baseCode);
        Assert.Empty(classes);

        Assert.False(EquivalenceKeyBuilder.TryRead("6204", out _, out _));
    }

    [Fact]
    public void Class_order_never_depends_on_the_culture() =>
        Assert.Equal("1|I+Z+İ-X", EquivalenceKeyBuilder.Build("1", ["Z", "İ-X", "I"]));
}
