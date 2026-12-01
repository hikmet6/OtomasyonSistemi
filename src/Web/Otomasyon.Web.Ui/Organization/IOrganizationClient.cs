using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Organization;

/// <summary>
/// The Organization module's API as the screens use it. The web client implements it over HTTP; the
/// future desktop app supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface IOrganizationClient
{
    Task<ApiResult<IReadOnlyList<BranchInfo>>> GetBranchesAsync();

    Task<ApiResult<BranchInfo>> CreateBranchAsync(CreateBranchRequest request);

    Task<ApiResult<BranchInfo>> UpdateBranchAsync(Guid id, UpdateBranchRequest request);
}

/// <summary>Turkish names for the location types.</summary>
public static class BranchNames
{
    public static readonly IReadOnlyList<BranchType> Types = [BranchType.Store, BranchType.Warehouse];

    public static string TypeOf(BranchType type) => type switch
    {
        BranchType.Store => "Mağaza",
        BranchType.Warehouse => "Depo",
        _ => string.Empty,
    };

    /// <summary>Splits what a person typed into ranges: one per line, or separated by commas or semicolons.</summary>
    public static IReadOnlyList<string> ParseRanges(string? text) =>
        [.. (text ?? string.Empty)
            .Split(['\n', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)];
}
