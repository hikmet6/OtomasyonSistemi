using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Client;

/// <summary>The Identity administration API over the browser's HTTP stack.</summary>
internal sealed class HttpIdentityAdminClient(HttpClient http) : IIdentityAdminClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<UserSummary>>> GetUsersAsync() => GetAsync<UserSummary>("api/users");

    public Task<ApiResult<UserSummary>> CreateUserAsync(CreateUserRequest request) =>
        SendAsync<UserSummary>(HttpMethod.Post, "api/users", request);

    public Task<ApiResult<UserSummary>> UpdateUserAsync(Guid id, UpdateUserRequest request) =>
        SendAsync<UserSummary>(HttpMethod.Put, $"api/users/{id}", request);

    public Task<ApiResult<UserSummary>> SetUserStatusAsync(Guid id, bool isActive) =>
        SendAsync<UserSummary>(HttpMethod.Put, $"api/users/{id}/status", new SetUserStatusRequest(isActive));

    public Task<ApiResult> ResetPasswordAsync(Guid id, string newPassword) =>
        SendAsync(HttpMethod.Post, $"api/users/{id}/password", new ResetPasswordRequest(newPassword));

    public Task<ApiResult> SetUserRolesAsync(Guid id, IReadOnlyList<Guid> roleIds, IReadOnlyList<Guid> opened) =>
        SendAsync(HttpMethod.Put, $"api/users/{id}/roles", new SetUserRolesRequest(roleIds, opened));

    public Task<ApiResult<IReadOnlyList<RoleReference>>> GetAssignableRolesAsync() => GetAsync<RoleReference>("api/users/assignable-roles");

    public Task<ApiResult<IReadOnlyList<RoleSummary>>> GetRolesAsync() => GetAsync<RoleSummary>("api/roles");

    public Task<ApiResult<RoleSummary>> CreateRoleAsync(string name) =>
        SendAsync<RoleSummary>(HttpMethod.Post, "api/roles", new CreateRoleRequest(name));

    public Task<ApiResult> SetRolePermissionsAsync(Guid id, IReadOnlyList<PermissionGrant> permissions, IReadOnlyList<PermissionGrant> opened) =>
        SendAsync(HttpMethod.Put, $"api/roles/{id}/permissions", new SetRolePermissionsRequest(permissions, opened));

    public Task<ApiResult<IReadOnlyList<PermissionDefinition>>> GetPermissionCatalogAsync() =>
        GetAsync<PermissionDefinition>("api/permissions");

    public Task<ApiResult<IReadOnlyList<EffectivePermission>>> GetEffectivePermissionsAsync(Guid userId, Channels channel) =>
        GetAsync<EffectivePermission>($"api/users/{userId}/effective-permissions?channel={channel}");

    public Task<ApiResult> SetUserPermissionsAsync(Guid id, IReadOnlyList<UserPermissionGrant> permissions, IReadOnlyList<UserPermissionGrant> opened) =>
        SendAsync(HttpMethod.Put, $"api/users/{id}/permissions", new SetUserPermissionsRequest(permissions, opened));

    public Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>> GetDevicesAsync() => GetAsync<RegisteredDeviceSummary>("api/devices");

    public Task<ApiResult<IReadOnlyList<UserReference>>> GetDeviceAssignableUsersAsync() => GetAsync<UserReference>("api/devices/assignable-users");

    public Task<ApiResult> ApproveDeviceAsync(Guid id, ApproveDeviceRequest request) =>
        SendAsync(HttpMethod.Post, $"api/devices/{id}/approve", request);

    public Task<ApiResult> RevokeDeviceAsync(Guid id) => SendAsync(HttpMethod.Post, $"api/devices/{id}/revoke", new { });

    public Task<ApiResult<IReadOnlyList<UserBranchAccessEntry>>> GetUserBranchAccessAsync(Guid userId) =>
        GetAsync<UserBranchAccessEntry>($"api/users/{userId}/branch-access");

    public Task<ApiResult> SetUserBranchAccessAsync(Guid userId, IReadOnlyList<UserBranchAccessEntry> access, IReadOnlyList<UserBranchAccessEntry> opened) =>
        SendAsync(HttpMethod.Put, $"api/users/{userId}/branch-access", new SetUserBranchAccessRequest(access, opened));


    private Task<ApiResult<IReadOnlyList<T>>> GetAsync<T>(string url) => api.GetListAsync<T>(url);

    private Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object body) => api.SendAsync<T>(method, url, body);

    private Task<ApiResult> SendAsync(HttpMethod method, string url, object body) => api.SendAsync(method, url, body);
}
