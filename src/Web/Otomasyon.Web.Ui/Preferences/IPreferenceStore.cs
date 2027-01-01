using Microsoft.JSInterop;

namespace Otomasyon.Web.Ui.Preferences;

/// <summary>
/// What the screens remember from one visit to the next, a text by key: the location chosen last, the label sheet. The browser keeps it itself; the desktop
/// app, whose web view forgets everything when the program ends, brings a store of its own.
/// </summary>
public interface IPreferenceStore
{
    /// <summary>
    /// The text kept under <paramref name="key"/>; null when there is none. A browser that refuses its storage (a private window) says so with a
    /// <see cref="JSException"/>, here and in <see cref="WriteAsync"/>, and the screen decides what that means; a store without a browser deals with its faults itself.
    /// </summary>
    Task<string?> ReadAsync(string key);

    Task WriteAsync(string key, string text);
}
