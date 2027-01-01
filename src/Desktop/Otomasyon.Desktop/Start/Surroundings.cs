using System.Windows;
using Microsoft.Extensions.Logging;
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

    /// <summary>Makes what looks for updates at a server and starts the updater, for the copy of the program that runs here.</summary>
    public Func<Uri, ILogger<ProgramUpdates>, ProgramUpdates> MakeUpdates { get; init; } =
        (server, log) => new ProgramUpdates(server, FeedKey.OfThisProgram(), VelopackLocator.Current, log);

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

    /// <summary>Ends the program.</summary>
    public required Action End { get; init; }
}
