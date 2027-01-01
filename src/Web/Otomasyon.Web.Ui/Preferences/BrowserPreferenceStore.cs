using Microsoft.JSInterop;

namespace Otomasyon.Web.Ui.Preferences;

/// <summary>The browser's own <c>localStorage</c>.</summary>
internal sealed class BrowserPreferenceStore(IJSRuntime js) : IPreferenceStore
{
    public async Task<string?> ReadAsync(string key) => await js.InvokeAsync<string?>("localStorage.getItem", key);

    public async Task WriteAsync(string key, string text) => await js.InvokeVoidAsync("localStorage.setItem", key, text);
}
