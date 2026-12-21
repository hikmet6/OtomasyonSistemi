using Otomasyon.Modules.Inventory.Receiving;

namespace Otomasyon.Modules.Inventory.Tests.Receiving;

/// <summary>
/// How a counted line splits at the control (T2-01, K5): D on the document, S sound, H damaged. Sound goods up to the
/// document go into Gelenler; damaged goods and the sound excess are held in Hasarlı; a shortage is what did not come.
/// Every unit that came is in exactly one place and in at most one discrepancy.
/// </summary>
public sealed class ReceiptSplitTests
{
    [Theory]
    // D, S, H      → Short, Excess, Damaged, Incoming, Held
    [InlineData(10, 10, 0, 0, 0, 0, 10, 0)]
    [InlineData(10, 8, 0, 2, 0, 0, 8, 0)]
    [InlineData(10, 12, 0, 0, 2, 0, 10, 2)]
    [InlineData(10, 8, 2, 0, 0, 2, 8, 2)]
    [InlineData(10, 7, 2, 1, 0, 2, 7, 2)]
    [InlineData(10, 9, 3, 0, 2, 3, 7, 5)]
    [InlineData(2, 1, 3, 0, 1, 3, 0, 4)]
    [InlineData(0, 2, 0, 0, 2, 0, 0, 2)]
    [InlineData(0, 0, 1, 0, 0, 1, 0, 1)]
    [InlineData(5, 0, 0, 5, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 0, 0, 0)]
    public void A_line_splits_without_counting_a_unit_twice(
        int document, int sound, int damaged, int shortage, int excess, int damagedHeld, int incoming, int held)
    {
        var split = ReceiptSplit.Of(document, sound, damaged);

        Assert.Equal(new ReceiptSplit(shortage, excess, damagedHeld, incoming, held), split);
        Assert.Equal(sound + damaged, split.Incoming + split.Held);
        Assert.Equal(split.Held, split.Excess + split.Damaged);
        Assert.Equal(Math.Max(0, document - sound - damaged), split.Shortage);
    }

    [Fact]
    public void Fractions_split_the_same_way()
    {
        Assert.Equal(new ReceiptSplit(0.25m, 0, 0.5m, 1.25m, 0.5m), ReceiptSplit.Of(2m, 1.25m, 0.5m));
        Assert.Equal(new ReceiptSplit(0, 0.125m, 0, 1m, 0.125m), ReceiptSplit.Of(1m, 1.125m, 0m));
    }

    [Fact]
    public void A_line_with_no_difference_has_none()
    {
        Assert.False(ReceiptSplit.Of(4, 4, 0).HasDifference);
        Assert.True(ReceiptSplit.Of(4, 3, 0).HasDifference);
        Assert.True(ReceiptSplit.Of(4, 4, 1).HasDifference);
        Assert.True(ReceiptSplit.Of(4, 3, 1).HasDifference);
    }
}
