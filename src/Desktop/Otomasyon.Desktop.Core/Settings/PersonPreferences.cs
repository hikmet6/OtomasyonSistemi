using Otomasyon.Web.Ui.Preferences;

namespace Otomasyon.Desktop.Core.Settings;

/// <summary>What the screens of one person remember, in the settings of the program.</summary>
internal sealed class PersonPreferences(DesktopSettings settings, string name) : IPreferenceStore
{
    public Task<string?> ReadAsync(string key) => Task.FromResult(settings.Recall(name, key));

    public Task WriteAsync(string key, string text)
    {
        settings.Keep(name, key, text);
        return Task.CompletedTask;
    }
}
