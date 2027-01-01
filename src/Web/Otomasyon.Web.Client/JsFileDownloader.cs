using Microsoft.JSInterop;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Web.Client;

/// <summary>Downloads and shows through a blob URL (wwwroot/js/download.js): the bytes go to the browser as a stream, not as base64 text.</summary>
internal sealed class JsFileDownloader(IJSRuntime js) : IFileDownloader
{
    public async Task DownloadAsync(string fileName, byte[] content, string contentType)
    {
        using var stream = new MemoryStream(content);
        using var reference = new DotNetStreamReference(stream);
        await js.InvokeVoidAsync("otomasyonDownload", fileName, contentType, reference);
    }

    public async Task OpenAsync(string contentType, Func<Task<ExcelFile?>> file)
    {
        await using var tab = await js.InvokeAsync<IJSObjectReference?>("otomasyonViewer.open");
        var shown = false;
        try
        {
            if (await file() is not { } found)
            {
                return;
            }

            if (tab is null)
            {
                await DownloadAsync(found.FileName, found.Content, contentType);
                return;
            }

            using var stream = new MemoryStream(found.Content);
            using var reference = new DotNetStreamReference(stream);
            await tab.InvokeVoidAsync("show", contentType, reference);
            shown = true;
        }
        finally
        {
            if (!shown && tab is not null)
            {
                await tab.InvokeVoidAsync("close");
            }
        }
    }
}
