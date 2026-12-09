namespace Otomasyon.Web.Ui.Inventory;

/// <summary>
/// Whether a count also keeps goods from coming into its shelf (the server's <c>Inventory:CountLock:BlocksEntry</c>, issue
/// 12), read once from the count summary and kept for the session, so the "Sayımda" hints say what is really locked
/// (review 12, platform I2). Null while it cannot be read (no right to see counts, no connection).
/// </summary>
public sealed class CountLockSetting(ICountsClient counts)
{
    private bool? locksEntry;

    public async Task<bool?> LocksEntryAsync()
    {
        if (locksEntry is null)
        {
            var summary = await counts.GetSummaryAsync(null);
            locksEntry = summary.Value?.LocksEntry;
        }

        return locksEntry;
    }
}
