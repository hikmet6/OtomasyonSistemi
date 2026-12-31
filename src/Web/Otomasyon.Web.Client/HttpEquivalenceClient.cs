using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Client;

/// <summary>The equivalence API over the browser HTTP stack.</summary>
internal sealed class HttpEquivalenceClient(HttpClient http) : IEquivalenceClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<EquivalenceStatus>> GetStatusAsync() => api.GetAsync<EquivalenceStatus>("api/equivalence/status");

    public Task<ApiResult<EquivalenceStatus>> RecomputeAsync() => api.SendAsync<EquivalenceStatus>(HttpMethod.Post, "api/equivalence/recompute", new { });

    public Task<ApiResult<IReadOnlyList<EquivalenceDefaultGroup>>> GetDefaultGroupsAsync() =>
        api.GetListAsync<EquivalenceDefaultGroup>("api/equivalence/default-groups");

    public Task<ApiResult<LoadEquivalenceDefaultsResult>> LoadDefaultsAsync(LoadEquivalenceDefaultsRequest request) =>
        api.SendAsync<LoadEquivalenceDefaultsResult>(HttpMethod.Post, "api/equivalence/load-defaults", request);

    public Task<ApiResult<IReadOnlyList<AffixDefinitionSummary>>> SearchAffixesAsync(
        string? query = null, Guid? categoryId = null, AffixPosition? position = null, Guid? brandId = null, bool? isActive = null, string? classCode = null) =>
        api.GetListAsync<AffixDefinitionSummary>("api/affixes" + Query(
            ("q", query), ("categoryId", categoryId?.ToString()), ("position", position?.ToString()), ("brandId", brandId?.ToString()),
            ("isActive", isActive?.ToString()), ("classCode", classCode)));

    public Task<ApiResult<AffixDefinitionSummary>> CreateAffixAsync(SaveAffixDefinitionRequest request) =>
        api.SendAsync<AffixDefinitionSummary>(HttpMethod.Post, "api/affixes", request);

    public Task<ApiResult<AffixDefinitionSummary>> UpdateAffixAsync(Guid id, SaveAffixDefinitionRequest request) =>
        api.SendAsync<AffixDefinitionSummary>(HttpMethod.Put, $"api/affixes/{id}", request);

    public Task<ApiResult> DeleteAffixAsync(Guid id) => api.DeleteAsync($"api/affixes/{id}");

    public Task<ApiResult<IReadOnlyList<UndefinedAffix>>> GetUndefinedAffixesAsync(Guid? rootCategoryId = null, string? query = null) =>
        api.GetListAsync<UndefinedAffix>("api/affixes/undefined" + Query(("rootCategoryId", rootCategoryId?.ToString()), ("q", query)));

    public Task<ApiResult<IReadOnlyList<EquivalenceClassInfo>>> GetClassesAsync() => api.GetListAsync<EquivalenceClassInfo>("api/equivalence/classes");

    public Task<ApiResult<IReadOnlyList<ClassRelationSummary>>> GetClassRelationsAsync(string? classCode = null) =>
        api.GetListAsync<ClassRelationSummary>("api/equivalence/class-relations" + Query(("classCode", classCode)));

    public Task<ApiResult<ClassRelationSummary>> CreateClassRelationAsync(SaveClassRelationRequest request) =>
        api.SendAsync<ClassRelationSummary>(HttpMethod.Post, "api/equivalence/class-relations", request);

    public Task<ApiResult> DeleteClassRelationAsync(Guid id) => api.DeleteAsync($"api/equivalence/class-relations/{id}");

    public Task<ApiResult<IReadOnlyList<BaseCodeAliasSummary>>> GetBaseAliasesAsync(Guid? categoryId = null, string? query = null) =>
        api.GetListAsync<BaseCodeAliasSummary>("api/equivalence/base-aliases" + Query(("categoryId", categoryId?.ToString()), ("q", query)));

    public Task<ApiResult<BaseCodeAliasSummary>> CreateBaseAliasAsync(SaveBaseCodeAliasRequest request) =>
        api.SendAsync<BaseCodeAliasSummary>(HttpMethod.Post, "api/equivalence/base-aliases", request);

    public Task<ApiResult<BaseCodeAliasSummary>> UpdateBaseAliasAsync(Guid id, SaveBaseCodeAliasRequest request) =>
        api.SendAsync<BaseCodeAliasSummary>(HttpMethod.Put, $"api/equivalence/base-aliases/{id}", request);

    public Task<ApiResult> DeleteBaseAliasAsync(Guid id) => api.DeleteAsync($"api/equivalence/base-aliases/{id}");

    public Task<ApiResult<IReadOnlyList<BaseCodeRuleSummary>>> GetBaseRulesAsync(Guid? categoryId = null, string? query = null) =>
        api.GetListAsync<BaseCodeRuleSummary>("api/equivalence/base-rules" + Query(("categoryId", categoryId?.ToString()), ("q", query)));

    public Task<ApiResult<BaseCodeRuleSummary>> CreateBaseRuleAsync(SaveBaseCodeRuleRequest request) =>
        api.SendAsync<BaseCodeRuleSummary>(HttpMethod.Post, "api/equivalence/base-rules", request);

    public Task<ApiResult<BaseCodeRuleSummary>> UpdateBaseRuleAsync(Guid id, SaveBaseCodeRuleRequest request) =>
        api.SendAsync<BaseCodeRuleSummary>(HttpMethod.Put, $"api/equivalence/base-rules/{id}", request);

    public Task<ApiResult> DeleteBaseRuleAsync(Guid id) => api.DeleteAsync($"api/equivalence/base-rules/{id}");

    public Task<ApiResult<IReadOnlyList<EquivalenceOverrideSummary>>> GetOverridesAsync(Guid? productId = null) =>
        api.GetListAsync<EquivalenceOverrideSummary>("api/equivalence/overrides" + Query(("productId", productId?.ToString())));

    public Task<ApiResult<EquivalenceOverrideSummary>> CreateOverrideAsync(SaveEquivalenceOverrideRequest request) =>
        api.SendAsync<EquivalenceOverrideSummary>(HttpMethod.Post, "api/equivalence/overrides", request);

    public Task<ApiResult<EquivalenceOverrideSummary>> UpdateOverrideAsync(Guid id, SaveEquivalenceOverrideRequest request) =>
        api.SendAsync<EquivalenceOverrideSummary>(HttpMethod.Put, $"api/equivalence/overrides/{id}", request);

    public Task<ApiResult> DeleteOverrideAsync(Guid id) => api.DeleteAsync($"api/equivalence/overrides/{id}");

    public Task<ApiResult<IReadOnlyList<EquivalenceGroupSummary>>> GetGroupsAsync(string? query = null) =>
        api.GetListAsync<EquivalenceGroupSummary>("api/equivalence/groups" + Query(("q", query)));

    public Task<ApiResult<IReadOnlyList<EquivalentProduct>>> GetGroupMembersAsync(Guid id) =>
        api.GetListAsync<EquivalentProduct>($"api/equivalence/groups/{id}/members");

    public Task<ApiResult<EquivalenceGroupSummary>> CreateGroupAsync(SaveEquivalenceGroupRequest request) =>
        api.SendAsync<EquivalenceGroupSummary>(HttpMethod.Post, "api/equivalence/groups", request);

    public Task<ApiResult<EquivalenceGroupSummary>> UpdateGroupAsync(Guid id, SaveEquivalenceGroupRequest request) =>
        api.SendAsync<EquivalenceGroupSummary>(HttpMethod.Put, $"api/equivalence/groups/{id}", request);

    public Task<ApiResult> DeleteGroupAsync(Guid id) => api.DeleteAsync($"api/equivalence/groups/{id}");

    public async Task<ApiResult<IReadOnlyList<EquivalentProduct>>> SetGroupMembersAsync(Guid id, SetEquivalenceGroupMembersRequest request)
    {
        var result = await api.SendAsync<List<EquivalentProduct>>(HttpMethod.Put, $"api/equivalence/groups/{id}/members", request);
        return result.Succeeded ? ApiResult<IReadOnlyList<EquivalentProduct>>.Success(result.Value!) : ApiResult<IReadOnlyList<EquivalentProduct>>.Failed(result.Errors);
    }

    public Task<ApiResult<ProductEquivalents>> GetEquivalentsAsync(Guid productId) => api.GetAsync<ProductEquivalents>($"api/products/{productId}/equivalents");

    public Task<ApiResult<DesignationPreview>> ParseAsync(Guid categoryId, Guid? brandId, string designation) =>
        api.GetAsync<DesignationPreview>("api/equivalence/parse" + Query(("categoryId", categoryId.ToString()), ("brandId", brandId?.ToString()), ("designation", designation)));

    private static string Query(params (string Name, string? Value)[] parameters)
    {
        var parts = parameters.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}").ToList();
        return parts.Count == 0 ? string.Empty : "?" + string.Join("&", parts);
    }
}
