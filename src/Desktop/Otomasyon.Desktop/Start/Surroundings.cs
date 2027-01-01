using System.Windows;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Start;

/// <summary>See <see cref="SingleInstance.Start(string, out OtherInstance?)"/>.</summary>
internal delegate SingleInstance? TakePlace(string dataFolder, out OtherInstance? other);

/// <summary>What the program does to the computer it runs on, so that its start can be tried without doing it.</summary>
internal sealed class Surroundings
{
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>See <see cref="Update.PackagedServer"/>.</summary>
    public Uri? PackagedServer { get; init; }

    public TakePlace TakePlace { get; init; } = SingleInstance.Start;

    public Func<WebEnvironment, Task> MakeBrowser { get; init; } = browser => browser.GetAsync();

    /// <summary>Opens a window of the program; the main one at the place it was left at.</summary>
    public Action<Window, WindowPlacement?> Show { get; init; } = (window, place) =>
    {
        place?.Restore(window);
        window.Show();
        window.Activate();
    };

    /// <summary>Opens a window over another one and returns when it is closed.</summary>
    public Action<Window, Window> ShowOver { get; init; } = (window, below) =>
    {
        window.Owner = below;
        window.ShowDialog();
    };

    /// <summary>Asks over a window for the place of a file.</summary>
    public Func<SaveRequest, Window, string?> AskPlace { get; init; } = SaveWindow.Ask;

    /// <summary>Ends the program.</summary>
    public required Action End { get; init; }
}
