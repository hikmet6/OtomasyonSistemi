using Microsoft.JSInterop;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Preferences;

namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// The location the search screens start from (owner ruling S5): the one chosen on a screen, remembered for the next visit;
/// otherwise the approved device's location; otherwise none. "All locations" chosen on purpose is remembered too, so the
/// device's location does not come back over it. The top-bar selector (issue 16b) reads and writes the same store.
/// </summary>
public sealed class LocationPreference(IPreferenceStore store, ISearchClient search)
{
    public const string StorageKey = "otomasyon.lokasyon";

    private const string None = "none";

    /// <summary>The last choice, in the words of the store, while the store does not have it: it is on its way there or was refused.</summary>
    private string? unstored;
    private bool storing;

    /// <summary>
    /// The starting location among the visible ones; null for all locations. A screen that needs one location (a stock
    /// form, <paramref name="allowAll"/> false) passes over "all locations" to the device's location (browser check B2). A caller that
    /// already asks for the device passes that call as <paramref name="device"/>, so it is asked once (review 16b B-3).
    /// </summary>
    public async Task<Guid?> InitialAsync(IReadOnlyCollection<Guid> visible, bool allowAll = true, Task<ApiResult<CurrentDeviceResponse>>? device = null)
    {
        var last = unstored ?? await ReadAsync();
        if (last == None && allowAll)
        {
            return null;
        }

        if (Guid.TryParse(last, out var chosen) && visible.Contains(chosen))
        {
            return chosen;
        }

        var current = await (device ?? search.GetCurrentDeviceAsync());
        return current.Value?.BranchId is { } branch && visible.Contains(branch) ? branch : null;
    }

    /// <summary>
    /// Raised with the new choice (null: all locations) whenever a screen or the top-bar selector remembers one (issue 16b):
    /// the home page and Bekleyen İşler follow it. Screens already open keep their own selector (Denetleyici kararı 5).
    /// </summary>
    public event Action<Guid?>? Changed;

    /// <summary>
    /// Remembers a choice made on a screen; null is "all locations". It counts at once. There is nothing to wait for: the store may be slow or
    /// never answer, and no screen may be held up by it.
    /// </summary>
    public void Remember(Guid? branchId)
    {
        unstored = branchId?.ToString() ?? None;
        Changed?.Invoke(branchId);
        if (!storing)
        {
            _ = StoreAsync();
        }
    }

    /// <summary>One text after the other, so that the last of two quick choices is the one that stays in the store.</summary>
    private async Task StoreAsync()
    {
        storing = true;
        string? tried = null;
        while (unstored is { } text && text != tried)
        {
            tried = text;
            try
            {
                await store.WriteAsync(StorageKey, text);
                if (unstored == text)
                {
                    // The store counts from now on: another tab of the browser may write its own choice there.
                    unstored = null;
                }
            }
            catch (Exception)
            {
                // Refused (a private window) or failed: the choice lasts until the program is closed.
            }
        }

        storing = false;
    }

    private async Task<string?> ReadAsync()
    {
        try
        {
            return await store.ReadAsync(StorageKey);
        }
        catch (JSException)
        {
            return null;
        }
    }
}
