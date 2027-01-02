using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Otomasyon.Desktop.Files;

/// <summary>A file that wants a place.</summary>
/// <param name="FileName">What it is to be called, unless the person wants another name.</param>
/// <param name="IsWanted">Whether the person who wanted it is still at work. When not, the window that asks closes by itself.</param>
internal sealed record SaveRequest(string FileName, FileKind Kind, Func<bool> IsWanted);

/// <summary>"Farklı kaydet", the window of Windows.</summary>
internal static partial class SaveWindow
{
    private const uint CloseIt = 0x0010;

    /// <summary>It shows the name of a file, so it is not to stand there much longer than the workspace it belongs to.</summary>
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(100);

    /// <returns>The whole path; null when the person gave none.</returns>
    public static string? Ask(SaveRequest request, Window over)
    {
        var window = Make(request.FileName, request.Kind);
        return WhileWanted(over, request.IsWanted, () => window.ShowDialog(over) == true) ? window.FileName : null;
    }

    internal static SaveFileDialog Make(string fileName, FileKind kind) => new()
    {
        FileName = fileName,
        DefaultExt = kind.Extension == ".*" ? "" : kind.Extension,
        Filter = $"{kind.Words} (*{kind.Extension})|*{kind.Extension}",
        // We ask that ourselves: a question of Windows over this one could not be closed by us.
        OverwritePrompt = false,
    };

    /// <summary>
    /// Runs something that opens a window of Windows and waits for it. These are no windows of WPF, which the main window closes when its person leaves.
    /// </summary>
    internal static T WhileWanted<T>(Window over, Func<bool> isWanted, Func<T> ask)
    {
        var handle = new WindowInteropHelper(over).Handle;
        var look = new DispatcherTimer(DispatcherPriority.Normal, over.Dispatcher) { Interval = Look };
        look.Tick += (_, _) =>
        {
            // It may have opened one of its own, "this is no name for a file": that one goes first, and it at the next look.
            if (!isWanted() && GetLastActivePopup(handle) is var last && last != handle)
            {
                PostMessage(last, CloseIt, 0, 0);
            }
        };
        look.Start();
        try
        {
            return ask();
        }
        finally
        {
            look.Stop();
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetLastActivePopup(nint window);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nint first, nint second);
}
