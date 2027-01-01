using System.Net.Http.Headers;
using Otomasyon.SharedKernel.Excel;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Http;

/// <summary>The Excel API (issue 13) over the host's HTTP stack, on its own <see cref="HttpClient"/> with a long timeout.</summary>
internal sealed class HttpExcelClient(HttpClient http) : IExcelClient
{
    /// <summary>How long an Excel call may take (a write of 50,000 cards on a slow server, a large export): 15 minutes.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(15);

    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<ImportTemplateInfo>>> TemplatesAsync() => api.GetListAsync<ImportTemplateInfo>("api/excel/templates");

    public Task<ApiResult<ExcelFile>> TemplateFileAsync(string key, string? query = null) =>
        api.FileAsync(Url($"api/excel/templates/{Uri.EscapeDataString(key)}/file", query), fallbackName: $"{key}.xlsx");

    public Task<ApiResult<ImportReport>> ImportAsync(string key, byte[] file, string fileName, ImportMode mode, string? expectedHash, string? query = null)
    {
        var parts = new List<string> { $"mode={(mode == ImportMode.AddAndUpdate ? "update" : "add")}" };
        if (expectedHash is not null)
        {
            parts.Add("commit=true");
            parts.Add($"expectedHash={Uri.EscapeDataString(expectedHash)}");
        }

        if (!string.IsNullOrEmpty(query))
        {
            parts.Add(query);
        }

        return api.PostContentAsync<ImportReport>($"api/excel/imports/{Uri.EscapeDataString(key)}?{string.Join("&", parts)}", Upload(file, fileName));
    }

    public Task<ApiResult<ExcelFile>> ErrorReportAsync(string key, byte[] file, string fileName, ImportMode mode, string? query = null) =>
        api.FileAsync(
            Url($"api/excel/imports/{Uri.EscapeDataString(key)}/error-report?mode={(mode == ImportMode.AddAndUpdate ? "update" : "add")}", query),
            Upload(file, fileName),
            "hata raporu.xlsx");

    public Task<ApiResult<ExcelFile>> ExportAsync(string key, string? query = null) =>
        api.FileAsync(Url($"api/excel/exports/{Uri.EscapeDataString(key)}", query), fallbackName: $"{key}.xlsx");

    private static string Url(string path, string? query) =>
        string.IsNullOrEmpty(query) ? path : path + (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + query;

    private static MultipartFormDataContent Upload(byte[] file, string fileName)
    {
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue(ExcelFile.ContentType);
        return new MultipartFormDataContent { { content, "file", fileName } };
    }
}
