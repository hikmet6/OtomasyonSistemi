using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>"Rafa geri alınacak" over the browser's HTTP stack.</summary>
internal sealed class HttpPutBackClient(HttpClient http) : IPutBackClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<PutBackList>> ListAsync(Guid? branchId) =>
        api.GetAsync<PutBackList>("api/put-back" + At(branchId));

    public Task<ApiResult<PutBackSummary>> GetSummaryAsync(Guid? branchId) =>
        api.GetAsync<PutBackSummary>("api/put-back/summary" + At(branchId));

    private static string At(Guid? branchId) => branchId is { } branch ? $"?branchId={branch}" : string.Empty;
}
