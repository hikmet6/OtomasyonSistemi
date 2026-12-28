using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests.Orders;

/// <summary>
/// What a movement that would take allocated goods does (T2-03, K10), for every kind there is: a new kind must be written
/// here, and one the rules do not know is refused and locked like a sale.
/// </summary>
public sealed class AllocationPolicyTests
{
    private const MovementKind Unknown = (MovementKind)200;

    public static TheoryData<MovementKind, bool, bool> Kinds => new()
    {
        // kind, trims the orders (otherwise it is refused), may lower what is free
        { MovementKind.Receipt, false, false },
        { MovementKind.OpeningBalance, false, false },
        { MovementKind.Sale, false, true },
        { MovementKind.Waste, true, true },
        { MovementKind.InternalUse, false, true },
        { MovementKind.Move, false, false },
        { MovementKind.Correction, false, false },
        { MovementKind.ConditionChange, false, false },
        { MovementKind.MarkDamaged, true, true },
        { MovementKind.RestoreFromDamaged, false, false },
        { MovementKind.Reserve, false, true },
        { MovementKind.Unreserve, false, false },
        { MovementKind.Deliver, false, true },
        { MovementKind.CountAdjustment, true, true },
        { MovementKind.Reversal, true, true },
        { MovementKind.GoodsReceipt, false, false },
        { MovementKind.ReceiptRelease, false, false },
        { MovementKind.SupplierReturn, false, false },
        { MovementKind.Pick, false, true },
        { MovementKind.TransferDispatch, false, false },
        { MovementKind.TransferReceipt, false, false },
        { MovementKind.TransferReturn, false, false },
        { MovementKind.TransferLoss, false, false },
        { Unknown, false, true },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_kind_has_its_policy(MovementKind kind, bool trims, bool lowers)
    {
        Assert.Equal(trims ? AllocationPolicy.Trim : AllocationPolicy.Refuse, MovementRules.PolicyFor(kind));
        Assert.Equal(lowers, MovementRules.MayLowerAvailable(kind));
    }

    [Fact]
    public void The_table_names_every_kind() =>
        Assert.Equal(Enum.GetValues<MovementKind>().Append(Unknown).Order(), Kinds.Select(k => k.Data.Item1).Order());

    /// <summary>The kinds left out of the lock are those that take nothing from a shelf or Gelenler, or put it back there.</summary>
    [Fact]
    public void A_kind_that_takes_from_shelves_and_puts_elsewhere_may_lower_what_is_free()
    {
        foreach (var kind in Enum.GetValues<MovementKind>().Where(k => k != MovementKind.Reversal))
        {
            var takes = MovementRules.SourceKinds(kind).Any(k => k is BinKind.Shelf or BinKind.Incoming);
            var staysThere = MovementRules.TargetKinds(kind) is { Count: > 0 } targets && targets.Any(k => k is BinKind.Shelf or BinKind.Incoming)
                && kind != MovementKind.CountAdjustment;
            Assert.Equal(takes && !staysThere, MovementRules.MayLowerAvailable(kind));
        }
    }
}
