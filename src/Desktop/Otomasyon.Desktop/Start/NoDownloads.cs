using Otomasyon.Desktop.Shell;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Start;

/// <summary>Holds the place of what hands files to the person until slice 07 writes that: it says so, so that nobody waits for a file.</summary>
internal sealed class NoDownloads(StatusLine status) : IFileDownloader
{
    public Task DownloadAsync(string fileName, byte[] content, string contentType) => SayAsync();

    public Task OpenAsync(string contentType, Func<Task<ExcelFile?>> file) => SayAsync();

    private Task SayAsync()
    {
        status.Say(ProgramTexts.NoDownloads, warning: true);
        return Task.CompletedTask;
    }
}
