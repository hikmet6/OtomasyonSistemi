namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// What a count lock (<c>Bin.CountLockId</c>, set by the count of issue 12) blocks. Issue 10's default: goods may not go
/// out of a bin being counted; goods may still come in. Issue 12 decides whether entries are blocked too; this is the
/// one place to change.
/// </summary>
internal static class CountLockPolicy
{
    public const string ExitMessage = "Raf sayımda; sayım bitene kadar bu raftan mal çıkamaz.";

    public const string EntryMessage = "Raf sayımda; sayım bitene kadar bu rafa mal konamaz.";

    public static bool BlocksExit => true;

    public static bool BlocksEntry => false;
}
