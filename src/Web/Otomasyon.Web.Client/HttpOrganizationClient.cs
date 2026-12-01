using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Organization;

namespace Otomasyon.Web.Client;

/// <summary>The Organization API over the browser's HTTP stack.</summary>
internal sealed class HttpOrganizationClient(HttpClient http) : IOrganizationClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<BranchInfo>>> GetBranchesAsync() => api.GetListAsync<BranchInfo>("api/branches");

    public Task<ApiResult<BranchInfo>> CreateBranchAsync(CreateBranchRequest request) =>
        api.SendAsync<BranchInfo>(HttpMethod.Post, "api/branches", request);

    public Task<ApiResult<BranchInfo>> UpdateBranchAsync(Guid id, UpdateBranchRequest request) =>
        api.SendAsync<BranchInfo>(HttpMethod.Put, $"api/branches/{id}", request);
}
