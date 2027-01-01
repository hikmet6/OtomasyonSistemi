using System.IO;
using System.Windows.Threading;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Windows;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Files;

/// <summary>
/// Hands files to the person at work in one workspace. To keep: at the place they choose, and nowhere else does the program write one. To read: in a tab.
/// Nothing is asked and no file name is shown while somebody else is at the computer.
/// </summary>
/// <param name="askPlace">Shows the window that asks for a place, and returns the path when it is closed.</param>
internal sealed class FileHandover(WorkspaceTabs tabs, StatusLine status, IOutsidePrograms outside, Questions questions, Func<SaveRequest, string?> askPlace)
    : IFileDownloader
{
    /// <summary>The one that is being saved. Two tabs may have made a file at the same time.</summary>
    private Task last = Task.CompletedTask;

    private bool IsPersonHere => tabs.Active.IsShown;

    public Task DownloadAsync(string fileName, byte[] content, string contentType) =>
        last = SaveAsync(last, FileNames.Clean(fileName), content, FileKind.Of(contentType));

    public async Task OpenAsync(string contentType, Func<Task<ExcelFile?>> file)
    {
        var asking = tabs.Active;
        if (await file() is not { } found)
        {
            return;
        }

        // The viewer would say of anything else, "[]" or nothing at all, that it cannot be opened, under a button of its own that does nothing here.
        if (contentType == FileKind.PdfType && !found.Content.AsSpan().StartsWith("%PDF-"u8))
        {
            status.Say(FileTexts.NoPdf(found.FileName), warning: true);
            return;
        }

        // Whoever has gone to another tab meanwhile may be typing there.
        var behind = tabs.Active != asking;
        // Without room for one more tab the tabs have said so.
        if (contentType != FileKind.PdfType || tabs.OpenDocument(found, behind) is null)
        {
            await DownloadAsync(found.FileName, found.Content, contentType);
        }
        else if (behind)
        {
            status.Say(FileTexts.OpenedBehind(found.FileName));
        }
    }

    private async Task SaveAsync(Task before, string name, byte[] content, FileKind kind)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        // Out of the event it is wanted in: a web view does not bear a window that waits inside one of its own.
        await Dispatcher.Yield();
        string path;
        while (true)
        {
            var chosen = IsPersonHere ? askPlace(new(name, kind, () => IsPersonHere)) : null;
            if (!IsPersonHere)
            {
                status.Say(FileTexts.NotAskedFor(name), warning: true);
                return;
            }

            if (chosen is null)
            {
                return;
            }

            path = chosen;
            name = Path.GetFileName(path);
            if (!File.Exists(path) || await questions.AskAsync(new(FileTexts.ReplaceQuestion, FileTexts.IsReplaced, FileTexts.Replace, name)))
            {
                break;
            }
        }

        if (await Task.Run(() => FileWriter.Write(path, content)) is var (refused, left))
        {
            status.Say(FileTexts.NotSaved(name, refused, left), warning: true);
            return;
        }

        status.Say(FileTexts.Saved(name), way: WayTo(path));
    }

    /// <summary>Apart from the saving: what the button holds lives as long as the message, and the bytes of the file are not to.</summary>
    private StatusWay WayTo(string path)
    {
        // With its last slash: without it Windows would rather start a program that is called as the folder is.
        var folder = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(path)!) + Path.DirectorySeparatorChar;
        return new(FileTexts.OpenFolder, () => outside.Open(folder));
    }
}
