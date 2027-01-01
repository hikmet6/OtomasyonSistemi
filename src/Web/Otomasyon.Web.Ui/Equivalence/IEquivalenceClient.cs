using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Equivalence;

/// <summary>
/// The equivalence engine's API as the screens use it (kept apart from <see cref="Catalog.ICatalogClient"/>). Otomasyon.Web.Http
/// implements it over HTTP for every host; every call returns a result instead of throwing.
/// </summary>
public interface IEquivalenceClient
{
    /// <summary>The dictionary version, the cards still being re-keyed and the undefined-affix count.</summary>
    Task<ApiResult<EquivalenceStatus>> GetStatusAsync();

    /// <summary>Re-keys every card in the background.</summary>
    Task<ApiResult<EquivalenceStatus>> RecomputeAsync();

    Task<ApiResult<IReadOnlyList<EquivalenceDefaultGroup>>> GetDefaultGroupsAsync();

    Task<ApiResult<LoadEquivalenceDefaultsResult>> LoadDefaultsAsync(LoadEquivalenceDefaultsRequest request);

    Task<ApiResult<IReadOnlyList<AffixDefinitionSummary>>> SearchAffixesAsync(
        string? query = null, Guid? categoryId = null, AffixPosition? position = null, Guid? brandId = null, bool? isActive = null, string? classCode = null);

    Task<ApiResult<AffixDefinitionSummary>> CreateAffixAsync(SaveAffixDefinitionRequest request);

    Task<ApiResult<AffixDefinitionSummary>> UpdateAffixAsync(Guid id, SaveAffixDefinitionRequest request);

    Task<ApiResult> DeleteAffixAsync(Guid id);

    /// <summary>The Tanımsız Ekler queue, the most common first.</summary>
    Task<ApiResult<IReadOnlyList<UndefinedAffix>>> GetUndefinedAffixesAsync(Guid? rootCategoryId = null, string? query = null);

    Task<ApiResult<IReadOnlyList<EquivalenceClassInfo>>> GetClassesAsync();

    Task<ApiResult<IReadOnlyList<ClassRelationSummary>>> GetClassRelationsAsync(string? classCode = null);

    Task<ApiResult<ClassRelationSummary>> CreateClassRelationAsync(SaveClassRelationRequest request);

    Task<ApiResult> DeleteClassRelationAsync(Guid id);

    Task<ApiResult<IReadOnlyList<BaseCodeAliasSummary>>> GetBaseAliasesAsync(Guid? categoryId = null, string? query = null);

    Task<ApiResult<BaseCodeAliasSummary>> CreateBaseAliasAsync(SaveBaseCodeAliasRequest request);

    Task<ApiResult<BaseCodeAliasSummary>> UpdateBaseAliasAsync(Guid id, SaveBaseCodeAliasRequest request);

    Task<ApiResult> DeleteBaseAliasAsync(Guid id);

    Task<ApiResult<IReadOnlyList<BaseCodeRuleSummary>>> GetBaseRulesAsync(Guid? categoryId = null, string? query = null);

    Task<ApiResult<BaseCodeRuleSummary>> CreateBaseRuleAsync(SaveBaseCodeRuleRequest request);

    Task<ApiResult<BaseCodeRuleSummary>> UpdateBaseRuleAsync(Guid id, SaveBaseCodeRuleRequest request);

    Task<ApiResult> DeleteBaseRuleAsync(Guid id);

    Task<ApiResult<IReadOnlyList<EquivalenceOverrideSummary>>> GetOverridesAsync(Guid? productId = null);

    Task<ApiResult<EquivalenceOverrideSummary>> CreateOverrideAsync(SaveEquivalenceOverrideRequest request);

    Task<ApiResult<EquivalenceOverrideSummary>> UpdateOverrideAsync(Guid id, SaveEquivalenceOverrideRequest request);

    Task<ApiResult> DeleteOverrideAsync(Guid id);

    Task<ApiResult<IReadOnlyList<EquivalenceGroupSummary>>> GetGroupsAsync(string? query = null);

    Task<ApiResult<IReadOnlyList<EquivalentProduct>>> GetGroupMembersAsync(Guid id);

    Task<ApiResult<EquivalenceGroupSummary>> CreateGroupAsync(SaveEquivalenceGroupRequest request);

    Task<ApiResult<EquivalenceGroupSummary>> UpdateGroupAsync(Guid id, SaveEquivalenceGroupRequest request);

    Task<ApiResult> DeleteGroupAsync(Guid id);

    /// <summary>Replaces the group's members; only cards of categories kept by hand may join.</summary>
    Task<ApiResult<IReadOnlyList<EquivalentProduct>>> SetGroupMembersAsync(Guid id, SetEquivalenceGroupMembersRequest request);

    /// <summary>A card's equivalents (exact, conditional, group), each with its reason.</summary>
    Task<ApiResult<ProductEquivalents>> GetEquivalentsAsync(Guid productId);

    /// <summary>How a full code reads for a category and brand (the live preview); nothing is saved.</summary>
    Task<ApiResult<DesignationPreview>> ParseAsync(Guid categoryId, Guid? brandId, string designation);
}

/// <summary>Turkish names for the equivalence enums.</summary>
public static class EquivalenceNames
{
    public static readonly IReadOnlyList<AffixPosition> Positions = [AffixPosition.Suffix, AffixPosition.Prefix, AffixPosition.Series];

    public static readonly IReadOnlyList<AffixEffect> Effects = [AffixEffect.Neutral, AffixEffect.Determining];

    public static readonly IReadOnlyList<ParseStatus> Statuses = [ParseStatus.Pending, ParseStatus.Parsed, ParseStatus.Ambiguous, ParseStatus.Manual];

    public static readonly IReadOnlyList<BaseCodeAliasKind> AliasKinds = [BaseCodeAliasKind.Full, BaseCodeAliasKind.Conditional];

    public static readonly IReadOnlyList<EquivalenceOverrideKind> OverrideKinds =
        [EquivalenceOverrideKind.Equivalent, EquivalenceOverrideKind.NotEquivalent, EquivalenceOverrideKind.Conditional];

    public static string Of(AffixPosition position) => position switch
    {
        AffixPosition.Suffix => "Sonek",
        AffixPosition.Prefix => "Önek",
        AffixPosition.Series => "Seri",
        _ => string.Empty,
    };

    public static string Of(AffixEffect? effect) => effect switch
    {
        AffixEffect.Neutral => "Nötr",
        AffixEffect.Determining => "Belirleyici",
        _ => string.Empty,
    };

    public static string Of(AffixSource source) => source switch
    {
        AffixSource.Excel => "Excel",
        AffixSource.Manual => "Elle",
        _ => string.Empty,
    };

    public static string Of(ParseStatus status) => status switch
    {
        ParseStatus.Pending => "Bekliyor",
        ParseStatus.Parsed => "Ayrıştı",
        ParseStatus.Ambiguous => "Belirsiz",
        ParseStatus.Manual => "Elle",
        _ => string.Empty,
    };

    public static string Of(BaseCodeAliasKind kind) => kind switch
    {
        BaseCodeAliasKind.Full => "Tam",
        BaseCodeAliasKind.Conditional => "Koşullu",
        _ => string.Empty,
    };

    public static string Of(EquivalenceOverrideKind kind) => kind switch
    {
        EquivalenceOverrideKind.Equivalent => "Eşdeğer",
        EquivalenceOverrideKind.NotEquivalent => "Değil",
        EquivalenceOverrideKind.Conditional => "Koşullu",
        _ => string.Empty,
    };

    /// <summary>The chip colour of a parse status: parsed green, ambiguous red, by hand blue, pending grey.</summary>
    public static MudBlazor.Color ColorOf(ParseStatus status) => status switch
    {
        ParseStatus.Parsed => MudBlazor.Color.Success,
        ParseStatus.Ambiguous => MudBlazor.Color.Error,
        ParseStatus.Manual => MudBlazor.Color.Info,
        _ => MudBlazor.Color.Default,
    };
}
