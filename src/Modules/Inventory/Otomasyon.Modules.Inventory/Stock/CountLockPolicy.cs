using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>Which way goods pass a bin: out of it or into it.</summary>
internal enum LockDirection
{
    Exit = 1,
    Entry = 2,
}

/// <summary>
/// The count lock setting (issue 12, S1): whether a count also keeps goods from coming into its shelf. Default yes (the
/// owner's choice a, ADR 0010); <c>Inventory:CountLock:BlocksEntry = false</c> lets entries in, and the approver then
/// sees what came in since the count started.
/// </summary>
internal sealed class CountLockOptions
{
    public const string Section = "Inventory:CountLock";

    public bool BlocksEntry { get; set; } = true;
}

/// <summary>
/// What a count lock (<c>Bin.CountLockId</c>, set by a count of issue 12) blocks: goods may never go out of a bin being
/// counted, a shelf or an area (T2-10), and may not come in while <see cref="CountLockOptions.BlocksEntry"/> says so. The count's own difference
/// passes: a <see cref="MovementKind.CountAdjustment"/> that carries the very count holding the lock as its document.
/// This is the one place the rule lives.
/// </summary>
internal static class CountLockPolicy
{
    public const string ExitMessage = "Raf sayımda; sayım bitene kadar bu raftan mal çıkamaz.";

    public const string EntryMessage = "Raf sayımda; sayım bitene kadar bu rafa mal konamaz.";

    public const string DeactivateMessage = "Raf sayımda; sayım bitene kadar pasife alınamaz.";

    public const string DeleteMessage = "Raf sayımda; sayım bitene kadar silinemez.";

    public static bool BlocksExit => true;

    public static string ExitMessageOf(BinKind place) => place switch
    {
        BinKind.Incoming => "Gelenler sayımda; sayım bitene kadar Gelenler'den mal çıkamaz.",
        BinKind.Damaged => "Hasarlı sayımda; sayım bitene kadar Hasarlı'dan mal çıkamaz.",
        _ => ExitMessage,
    };

    public static string EntryMessageOf(BinKind place) => place switch
    {
        BinKind.Incoming => "Gelenler sayımda; sayım bitene kadar Gelenler'e mal konamaz.",
        BinKind.Damaged => "Hasarlı sayımda; sayım bitene kadar Hasarlı'ya mal konamaz.",
        _ => EntryMessage,
    };

    /// <summary>Why the goods may not pass the bin this way; null when they may. The message names the area when it is one (T2-10, K4).</summary>
    public static string? Check(LockDirection direction, Guid? lockId, Guid? ownCount, bool blocksEntry, BinKind place = BinKind.Shelf)
    {
        if (lockId is null || (ownCount is not null && ownCount == lockId))
        {
            return null;
        }

        return direction switch
        {
            LockDirection.Exit when BlocksExit => ExitMessageOf(place),
            LockDirection.Entry when blocksEntry => EntryMessageOf(place),
            _ => null,
        };
    }

    /// <summary>The count a movement is the difference of: only a count adjustment that names a count as its document.</summary>
    public static Guid? OwnCount(MovementKind kind, DocumentRef document) =>
        kind == MovementKind.CountAdjustment && document.Kind == DocumentKind.CountSession && document.Id != Guid.Empty ? document.Id : null;
}
