using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Start;

/// <summary>Something the program cannot work without, in plain words: what is wrong, and what the person can do.</summary>
/// <param name="NeedsRuntime">It goes away with what Microsoft offers on its page.</param>
internal sealed record Problem(string Title, string Text, bool NeedsRuntime = false)
{
    public static Problem NotStarted { get; } = new(ProgramTexts.NotStarted, ProgramTexts.NotStartedText);

    public static Problem Of(DataFolderProblem problem, string folder) => new(
        ProgramTexts.DataFolder,
        ProgramTexts.Folder(
            problem switch
            {
                DataFolderProblem.NoRight => ProgramTexts.FolderNoRight,
                DataFolderProblem.DiskFull => ProgramTexts.FolderDiskFull,
                _ => ProgramTexts.FolderNotThere,
            },
            folder));

    public static Problem Of(TabProblem problem, string folder) => problem switch
    {
        TabProblem.RuntimeMissing => new(ProgramTexts.RuntimeMissing, ProgramTexts.RuntimeMissingText, NeedsRuntime: true),
        TabProblem.RuntimeTooOld => new(ProgramTexts.RuntimeTooOld, ProgramTexts.RuntimeTooOldText, NeedsRuntime: true),
        TabProblem.FolderNotWritable => new(ProgramTexts.DataFolder, ProgramTexts.Folder(ProgramTexts.BrowserFolder, folder)),
        _ => new(ProgramTexts.BrowserNotStarted, ProgramTexts.BrowserNotStartedText),
    };
}
