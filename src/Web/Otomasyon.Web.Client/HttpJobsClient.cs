using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Jobs;

namespace Otomasyon.Web.Client;

/// <summary>Zamanlanmış İşler over the browser's HTTP stack.</summary>
internal sealed class HttpJobsClient(HttpClient http) : IJobsClient
{
    /// <summary>What the server says of a key it does not know, in the title that <see cref="ApiHttp"/> does not read.</summary>
    private const string Unknown = "Böyle bir zamanlanmış iş yok.";

    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<JobSummary>>> GetJobsAsync() => api.GetListAsync<JobSummary>("api/jobs");

    public Task<ApiResult<JobSummary>> SaveAsync(string key, SaveJobRequest request) => api.SendAsync<JobSummary>(HttpMethod.Put, Of(key), request);

    public Task<ApiResult<JobPreview>> GetPreviewAsync(string key, int? setting) =>
        api.GetAsync<JobPreview>($"{Of(key)}/preview" + (setting is { } value ? $"?setting={value}" : string.Empty), notFound: Unknown);

    public Task<ApiResult<JobRunItem>> RunAsync(string key, RunJobRequest request) =>
        api.SendAsync<JobRunItem>(HttpMethod.Post, $"{Of(key)}/run", request);

    public Task<ApiResult<JobRunPage>> GetRunsAsync(string key, long? before, int take) =>
        api.GetAsync<JobRunPage>($"{Of(key)}/runs?take={take}" + (before is { } id ? $"&before={id}" : string.Empty), notFound: Unknown);

    private static string Of(string key) => $"api/jobs/{Uri.EscapeDataString(key)}";
}
