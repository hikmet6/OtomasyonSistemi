using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The count API over the browser's HTTP stack.</summary>
internal sealed class HttpCountsClient(HttpClient http) : ICountsClient
{
    private const string NotFound = "Sayım bulunamadı.";

    private readonly ApiHttp api = new(http);

    public Task<ApiResult<CountDetail>> StartAsync(StartCountRequest request) =>
        api.SendAsync<CountDetail>(HttpMethod.Post, "api/counts", request);

    public Task<ApiResult<CountList>> ListAsync(CountListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<CountList>($"api/counts?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<CountSummary>> GetSummaryAsync(Guid? branchId) =>
        api.GetAsync<CountSummary>(branchId is { } branch ? $"api/counts/summary?branchId={branch}" : "api/counts/summary");

    public Task<ApiResult<UncountedBinList>> GetUncountedAsync(UncountedQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<UncountedBinList>($"api/counts/uncounted?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<CountTaskList>> GetTasksAsync(CountTaskQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<CountTaskList>($"api/counts/tasks?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<CountDetail>> GetAsync(Guid id) =>
        api.GetAsync<CountDetail>($"api/counts/{id}", notFound: NotFound);

    public Task<ApiResult<CountDetail>> AddLinesAsync(Guid id, AddCountLinesRequest request) =>
        api.SendAsync<CountDetail>(HttpMethod.Post, $"api/counts/{id}/lines", request);

    public Task<ApiResult<CountDetail>> ChangeLineAsync(Guid id, Guid lineId, ChangeCountLineRequest request) =>
        api.SendAsync<CountDetail>(HttpMethod.Put, $"api/counts/{id}/lines/{lineId}", request);

    public Task<ApiResult> DeleteLineAsync(Guid id, Guid lineId) =>
        api.DeleteAsync($"api/counts/{id}/lines/{lineId}");

    public Task<ApiResult<SubmitCountResult>> SubmitAsync(Guid id, SubmitCountRequest request) =>
        api.SendAsync<SubmitCountResult>(HttpMethod.Post, $"api/counts/{id}/submit", request);

    public Task<ApiResult<CountReview>> GetReviewAsync(Guid id) =>
        api.GetAsync<CountReview>($"api/counts/{id}/review", notFound: NotFound);

    public Task<ApiResult<ApproveCountResult>> ApproveAsync(Guid id, ApproveCountRequest request) =>
        api.SendAsync<ApproveCountResult>(HttpMethod.Post, $"api/counts/{id}/approve", request);

    public Task<ApiResult<CountDetail>> ReturnAsync(Guid id, ReturnCountRequest request) =>
        api.SendAsync<CountDetail>(HttpMethod.Post, $"api/counts/{id}/return", request);

    public Task<ApiResult<CountDetail>> CancelAsync(Guid id, CancelCountRequest request) =>
        api.SendAsync<CountDetail>(HttpMethod.Post, $"api/counts/{id}/cancel", request);

    public Task<ApiResult<CountDifferenceList>> GetDifferencesAsync(CountDifferenceQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<CountDifferenceList>($"api/counts/differences?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<MissingList>> GetMissingAsync(MissingQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<MissingList>($"api/counts/missing?{query.ToQueryString()}", cancellationToken);
}
