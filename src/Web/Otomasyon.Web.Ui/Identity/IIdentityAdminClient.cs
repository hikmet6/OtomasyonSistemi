using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Web.Ui.Identity;

/// <summary>
/// The Identity module's administration API as the screens use it. The web client implements it over
/// HTTP; the future desktop app supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface IIdentityAdminClient
{
    Task<ApiResult<IReadOnlyList<UserSummary>>> GetUsersAsync();

    Task<ApiResult<UserSummary>> CreateUserAsync(CreateUserRequest request);

    Task<ApiResult<UserSummary>> UpdateUserAsync(Guid id, UpdateUserRequest request);

    Task<ApiResult<UserSummary>> SetUserStatusAsync(Guid id, bool isActive);

    Task<ApiResult> ResetPasswordAsync(Guid id, string newPassword);

    Task<ApiResult> SetUserRolesAsync(Guid id, IReadOnlyList<Guid> roleIds);

    /// <summary>Roles by id and name for pickers; needs only the right to manage users.</summary>
    Task<ApiResult<IReadOnlyList<RoleReference>>> GetAssignableRolesAsync();

    Task<ApiResult<IReadOnlyList<RoleSummary>>> GetRolesAsync();

    Task<ApiResult<RoleSummary>> CreateRoleAsync(string name);

    Task<ApiResult> SetRolePermissionsAsync(Guid id, IReadOnlyList<PermissionGrant> permissions);

    Task<ApiResult<IReadOnlyList<PermissionDefinition>>> GetPermissionCatalogAsync();

    Task<ApiResult<IReadOnlyList<EffectivePermission>>> GetEffectivePermissionsAsync(Guid userId, Channels channel);

    Task<ApiResult> SetUserPermissionsAsync(Guid id, IReadOnlyList<UserPermissionGrant> permissions);

    /// <summary>Registered devices, pending ones first.</summary>
    Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>> GetDevicesAsync();

    /// <summary>Active users for limiting a device to some of them; needs only the right to manage devices.</summary>
    Task<ApiResult<IReadOnlyList<UserReference>>> GetDeviceAssignableUsersAsync();

    Task<ApiResult> ApproveDeviceAsync(Guid id, ApproveDeviceRequest request);

    Task<ApiResult> RevokeDeviceAsync(Guid id);

    /// <summary>The locations a user may view or operate at; needs the right to view users.</summary>
    Task<ApiResult<IReadOnlyList<UserBranchAccessEntry>>> GetUserBranchAccessAsync(Guid userId);

    /// <summary>Replaces the user's location access with the given list.</summary>
    Task<ApiResult> SetUserBranchAccessAsync(Guid userId, IReadOnlyList<UserBranchAccessEntry> access);
}
