using System.Windows;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop;

/// <summary>What the start of the program has made, for its window.</summary>
internal sealed class ProgramParts
{
    public required DesktopCore Core { get; init; }

    /// <summary>Makes what somebody's workspace is on the screen, with the browser's pages in its tabs. The window asks once for each workspace.</summary>
    public required Func<Workspace, WorkspaceView> MakeView { get; init; }

    /// <summary>Makes the browser behind the tabs, or throws what is wrong with it. It may be asked again.</summary>
    public required Func<Task> MakeBrowser { get; init; }

    public required IOutsidePrograms Outside { get; init; }

    public required DataFolder Folder { get; init; }

    public required string Version { get; init; }

    /// <summary>See <see cref="Update.PackagedServer"/>.</summary>
    public required Uri? PackagedServer { get; init; }

    public required UpdateWatch Updates { get; init; }

    /// <summary>The clock the end of the program is measured with.</summary>
    public required TimeProvider Clock { get; init; }

    public required ILogger<MainWindow> Log { get; init; }

    /// <summary>Shows a window that waits for an answer over another one, and returns when it is closed.</summary>
    public required Action<Window, Window> ShowOver { get; init; }

    /// <summary>See <see cref="Windows.InFront.Is"/>.</summary>
    public required Func<Window, bool> IsInFront { get; init; }

    /// <summary>Keeps the place of the main window, which is about to close.</summary>
    public required Action<Window> SavePlace { get; init; }
}
