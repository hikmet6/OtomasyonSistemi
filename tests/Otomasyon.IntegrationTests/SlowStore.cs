using Otomasyon.Web.Ui.Preferences;

namespace Otomasyon.IntegrationTests;

/// <summary>What a browser keeps, in the browser's own time: a text is there only when its <see cref="Writing"/> is over, and not at all when that failed.</summary>
internal sealed class SlowStore : IPreferenceStore
{
    /// <summary>What the texts written from now on wait for.</summary>
    public Task Writing { get; set; } = Task.CompletedTask;

    /// <summary>The texts in the order they came to be kept; the last one is there.</summary>
    public List<string> Kept { get; } = [];

    /// <summary>How many texts were to be kept.</summary>
    public int Asked { get; private set; }

    public Task<string?> ReadAsync(string key) => Task.FromResult(Kept.LastOrDefault());

    public async Task WriteAsync(string key, string text)
    {
        Asked++;
        await Writing;
        Kept.Add(text);
    }
}
