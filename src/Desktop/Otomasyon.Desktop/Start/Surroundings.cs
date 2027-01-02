using System.Windows;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Update;
using Otomasyon.Desktop.Windows;
using Velopack.Locators;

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

    /// <summary>The key that signs the updates.</summary>
    public Func<FeedKey?> UpdateKey { get; init; } = FeedKey.OfThisProgram;

    /// <summary>Where the copy of the program that runs here is installed, and how its updater is started.</summary>
    public Func<IVelopackLocator> Installation { get; init; } = () => VelopackLocator.Current;

    public Func<WebEnvironment, Task> MakeBrowser { get; init; } = browser => browser.GetAsync();

    /// <summary>Opens a window of the program; the main one at the place it was left at.</summary>
    public Action<Window, WindowPlacement?> Show { get; init; } = (window, place) =>
    {
        place?.Restore(window);
        window.Show();
        window.Activate();
    };

    /// <summary>Opens the main window without coming in between what the person does in another program.</summary>
    public Action<Window, WindowPlacement> ShowBehind { get; init; } = (window, place) =>
    {
        place.RestoreToTaskbar(window);
        window.Show();
    };

    /// <summary>Opens a window over another one and returns when it is closed.</summary>
    public Action<Window, Window> ShowOver { get; init; } = (window, below) =>
    {
        window.Owner = below;
        window.ShowDialog();
    };

    /// <summary>See <see cref="InFront.Is"/>.</summary>
    public Func<Window, bool> IsInFront { get; init; } = InFront.Is;

    /// <summary>Asks over a window for the place of a file.</summary>
    public Func<SaveRequest, Window, string?> AskPlace { get; init; } = SaveWindow.Ask;

    /// <summary>Ends the program.</summary>
    public required Action End { get; init; }
}
