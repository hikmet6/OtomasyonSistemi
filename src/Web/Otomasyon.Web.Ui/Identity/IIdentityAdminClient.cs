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

    /// <summary>Replaces the user's roles; refused when they are no longer <paramref name="opened"/>, the ones the screen read.</summary>
    Task<ApiResult> SetUserRolesAsync(Guid id, IReadOnlyList<Guid> roleIds, IReadOnlyList<Guid> opened);

    /// <summary>Roles by id and name for pickers; needs only the right to manage users.</summary>
    Task<ApiResult<IReadOnlyList<RoleReference>>> GetAssignableRolesAsync();

    Task<ApiResult<IReadOnlyList<RoleSummary>>> GetRolesAsync();

    Task<ApiResult<RoleSummary>> CreateRoleAsync(string name);

    /// <summary>Replaces the role's permissions; refused when they are no longer <paramref name="opened"/>, the ones the screen read.</summary>
    Task<ApiResult> SetRolePermissionsAsync(Guid id, IReadOnlyList<PermissionGrant> permissions, IReadOnlyList<PermissionGrant> opened);

    Task<ApiResult<IReadOnlyList<PermissionDefinition>>> GetPermissionCatalogAsync();

    Task<ApiResult<IReadOnlyList<EffectivePermission>>> GetEffectivePermissionsAsync(Guid userId, Channels channel);

    /// <summary>Replaces the user's personal permissions; refused when they are no longer <paramref name="opened"/>, the ones the screen read.</summary>
    Task<ApiResult> SetUserPermissionsAsync(Guid id, IReadOnlyList<UserPermissionGrant> permissions, IReadOnlyList<UserPermissionGrant> opened);

    /// <summary>Registered devices, pending ones first.</summary>
    Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>> GetDevicesAsync();

    /// <summary>Active users for limiting a device to some of them; needs only the right to manage devices.</summary>
    Task<ApiResult<IReadOnlyList<UserReference>>> GetDeviceAssignableUsersAsync();

    Task<ApiResult> ApproveDeviceAsync(Guid id, ApproveDeviceRequest request);

    Task<ApiResult> RevokeDeviceAsync(Guid id);

    /// <summary>The locations a user may view or operate at; needs the right to view users.</summary>
    Task<ApiResult<IReadOnlyList<UserBranchAccessEntry>>> GetUserBranchAccessAsync(Guid userId);

    /// <summary>Replaces the user's location access with the given list; refused when it is no longer <paramref name="opened"/>, the one the screen read.</summary>
    Task<ApiResult> SetUserBranchAccessAsync(Guid userId, IReadOnlyList<UserBranchAccessEntry> access, IReadOnlyList<UserBranchAccessEntry> opened);
}
