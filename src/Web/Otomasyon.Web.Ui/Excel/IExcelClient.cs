using Otomasyon.SharedKernel.Excel;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Excel;

/// <summary>A downloaded file: its name (from the server) and its bytes.</summary>
public sealed record ExcelFile(string FileName, byte[] Content)
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>
/// The Excel API (issue 13) as the screens use it: templates, import (dry run and write), error report, export. The web
/// client implements it over HTTP; the future desktop app supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface IExcelClient
{
    Task<ApiResult<IReadOnlyList<ImportTemplateInfo>>> TemplatesAsync();

    Task<ApiResult<ExcelFile>> TemplateFileAsync(string key, string? query = null);

    /// <summary>A dry run (<paramref name="expectedHash"/> null) or a write bound to the dry run's file hash.</summary>
    Task<ApiResult<ImportReport>> ImportAsync(string key, byte[] file, string fileName, ImportMode mode, string? expectedHash, string? query = null);

    Task<ApiResult<ExcelFile>> ErrorReportAsync(string key, byte[] file, string fileName, ImportMode mode, string? query = null);

    /// <summary>"Excel'e aktar": the list <paramref name="key"/> with the screen's filters as a query string (without '?').</summary>
    Task<ApiResult<ExcelFile>> ExportAsync(string key, string? query = null);
}

/// <summary>Hands a file to the user: to keep (the browser's download; the desktop app's save dialog) or to read and print.</summary>
public interface IFileDownloader
{
    Task DownloadAsync(string fileName, byte[] content, string contentType);

    /// <summary>
    /// Shows a file to read and to print (the browser: a new tab; the desktop app: the viewer of the computer). Called first thing after
    /// the press: a browser opens the tab only then, and <paramref name="file"/> is asked for afterwards. Null from it, the caller having
    /// said why, shows nothing. Where nothing can be opened the file is downloaded.
    /// </summary>
    Task OpenAsync(string contentType, Func<Task<ExcelFile?>> file);
}
