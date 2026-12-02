using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.Web.Client;

/// <summary>The Parties API over the browser's HTTP stack.</summary>
internal sealed class HttpPartiesClient(HttpClient http) : IPartiesClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<PartyListItem>>> SearchAsync(string? query) =>
        api.GetListAsync<PartyListItem>(query is null ? "api/parties" : $"api/parties?q={Uri.EscapeDataString(query)}");

    public Task<ApiResult<PartySummary>> GetAsync(Guid id) => api.GetAsync<PartySummary>($"api/parties/{id}");

    public Task<ApiResult<PartySummary>> CreateAsync(SavePartyRequest request) =>
        api.SendAsync<PartySummary>(HttpMethod.Post, "api/parties", request);

    public Task<ApiResult<PartySummary>> UpdateAsync(Guid id, SavePartyRequest request) =>
        api.SendAsync<PartySummary>(HttpMethod.Put, $"api/parties/{id}", request);
}
