using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests.Counts;

/// <summary>
/// The count lock (issue 12, S1 a): no goods out of a counted shelf and, while the setting says so (the default), none
/// in; only the count's own difference passes, and only when the movement carries that count as its document.
/// </summary>
public sealed class CountLockPolicyTests
{
    private static readonly Guid Count = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid Other = Guid.Parse("00000000-0000-0000-0000-0000000000c2");

    public static TheoryData<bool, Guid?, Guid?, bool, string?> Matrix => new()
    {
        // exit (else entry), the bin's lock, the movement's own count, entries blocked, expected message
        { true, null, null, true, null },
        { false, null, null, true, null },
        { true, Count, null, true, CountLockPolicy.ExitMessage },
        { false, Count, null, true, CountLockPolicy.EntryMessage },
        { false, Count, null, false, null },
        { true, Count, null, false, CountLockPolicy.ExitMessage },
        { true, Count, Count, true, null },
        { false, Count, Count, true, null },
        { true, Count, Other, true, CountLockPolicy.ExitMessage },
        { false, Count, Other, true, CountLockPolicy.EntryMessage },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void The_lock_blocks_by_direction_and_lets_the_counts_own_difference_through(
        bool exit, Guid? lockId, Guid? ownCount, bool blocksEntry, string? expected) =>
        Assert.Equal(expected, CountLockPolicy.Check(exit ? LockDirection.Exit : LockDirection.Entry, lockId, ownCount, blocksEntry));

    [Theory]
    [InlineData(BinKind.Shelf, CountLockPolicy.ExitMessage, CountLockPolicy.EntryMessage)]
    [InlineData(BinKind.Incoming, "Gelenler sayımda; sayım bitene kadar Gelenler'den mal çıkamaz.", "Gelenler sayımda; sayım bitene kadar Gelenler'e mal konamaz.")]
    [InlineData(BinKind.Damaged, "Hasarlı sayımda; sayım bitene kadar Hasarlı'dan mal çıkamaz.", "Hasarlı sayımda; sayım bitene kadar Hasarlı'ya mal konamaz.")]
    public void The_message_names_the_place_that_is_counted(BinKind place, string exit, string entry)
    {
        Assert.Equal(exit, CountLockPolicy.Check(LockDirection.Exit, Count, null, true, place));
        Assert.Equal(entry, CountLockPolicy.Check(LockDirection.Entry, Count, null, true, place));
    }

    [Fact]
    public void Only_a_count_adjustment_carrying_a_count_is_its_own_difference()
    {
        Assert.Equal(Count, CountLockPolicy.OwnCount(MovementKind.CountAdjustment, new DocumentRef(DocumentKind.CountSession, Count)));
        Assert.Null(CountLockPolicy.OwnCount(MovementKind.CountAdjustment, DocumentRef.None));
        Assert.Null(CountLockPolicy.OwnCount(MovementKind.Sale, new DocumentRef(DocumentKind.CountSession, Count)));
        Assert.Null(CountLockPolicy.OwnCount(MovementKind.CountAdjustment, new DocumentRef(DocumentKind.Reservation, Count)));
    }

    [Fact]
    public void Entries_are_locked_by_default() => Assert.True(new CountLockOptions().BlocksEntry);
}
