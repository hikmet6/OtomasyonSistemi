using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.Web.Client;

/// <summary>The Parties API over the browser's HTTP stack.</summary>
internal sealed class HttpPartiesClient(HttpClient http) : IPartiesClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<PartyListItem>>> ListAsync(string? query, string? role = null) =>
        api.GetListAsync<PartyListItem>("api/parties?list=true"
            + (query is null ? string.Empty : $"&q={Uri.EscapeDataString(query)}")
            + (role is null ? string.Empty : $"&role={Uri.EscapeDataString(role)}"));

    public Task<ApiResult<IReadOnlyList<PartyListItem>>> SearchAsync(string? query, string? role = null, bool activeOnly = false)
    {
        var parts = new List<string>();
        if (query is not null)
        {
            parts.Add($"q={Uri.EscapeDataString(query)}");
        }

        if (role is not null)
        {
            parts.Add($"role={Uri.EscapeDataString(role)}");
        }

        if (activeOnly)
        {
            parts.Add("active=true");
        }

        return api.GetListAsync<PartyListItem>(parts.Count == 0 ? "api/parties" : "api/parties?" + string.Join("&", parts));
    }

    public Task<ApiResult<PartySummary>> GetAsync(Guid id) => api.GetAsync<PartySummary>($"api/parties/{id}");

    public Task<ApiResult<PartyListItem>> GetRetailAsync() => api.GetAsync<PartyListItem>("api/parties/retail");

    public Task<ApiResult<PartySummary>> CreateAsync(SavePartyRequest request) =>
        api.SendAsync<PartySummary>(HttpMethod.Post, "api/parties", request);

    public Task<ApiResult<PartySummary>> UpdateAsync(Guid id, SavePartyRequest request) =>
        api.SendAsync<PartySummary>(HttpMethod.Put, $"api/parties/{id}", request);

    public Task<ApiResult<PartySummary>> MakeCustomerAsync(Guid id) =>
        api.SendAsync<PartySummary>(HttpMethod.Post, $"api/parties/{id}/make-customer", new { });
}
