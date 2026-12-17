using Microsoft.JSInterop;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// The location the search screens start from (owner ruling S5): the one chosen on a screen, remembered in the browser;
/// otherwise the approved device's location; otherwise none. "All locations" chosen on purpose is remembered too, so the
/// device's location does not come back over it. The top-bar selector (issue 16b) reads and writes the same store.
/// </summary>
public sealed class LocationPreference(IJSRuntime js, ISearchClient search)
{
    public const string StorageKey = "otomasyon.lokasyon";

    private const string None = "none";

    /// <summary>
    /// The starting location among the visible ones; null for all locations. A screen that needs one location (a stock
    /// form, <paramref name="allowAll"/> false) passes over "all locations" to the device's location (browser check B2). A caller that
    /// already asks for the device passes that call as <paramref name="device"/>, so it is asked once (review 16b B-3).
    /// </summary>
    public async Task<Guid?> InitialAsync(IReadOnlyCollection<Guid> visible, bool allowAll = true, Task<ApiResult<CurrentDeviceResponse>>? device = null)
    {
        var stored = await ReadAsync();
        if (stored == None && allowAll)
        {
            return null;
        }

        if (Guid.TryParse(stored, out var chosen) && visible.Contains(chosen))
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

    /// <summary>Remembers a choice made on a screen; null is "all locations".</summary>
    public async Task RememberAsync(Guid? branchId)
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, branchId?.ToString() ?? None);
        }
        catch (JSException)
        {
            // Storage refused (private mode): the choice lasts only for this page.
        }

        Changed?.Invoke(branchId);
    }

    private async Task<string?> ReadAsync()
    {
        try
        {
            return await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
        }
        catch (JSException)
        {
            return null;
        }
    }
}
