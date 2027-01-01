using System.Windows;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The inside of a tab as the frame around it knows it: <see cref="TabView"/>, and in the tests of the frame something that starts no browser. What its
/// members mean stands there.
/// </summary>
internal interface ITabView
{
    event Action<string>? TitleChanged;

    event Action<TabLink>? OpenRequested;

    event Action? ProblemChanged;

    event Action? StartingChanged;

    /// <summary>What stands in the window.</summary>
    FrameworkElement Element { get; }

    TabProblem? Problem { get; }

    bool IsStarting { get; }

    void TakeFocus();

    void StandOver();

    Task SeenAsync();

    Task ReloadAsync();

    Task CloseAsync();
}
