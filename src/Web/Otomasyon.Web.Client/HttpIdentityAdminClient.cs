using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Client;

/// <summary>The Identity administration API over the browser's HTTP stack.</summary>
internal sealed class HttpIdentityAdminClient(HttpClient http) : IIdentityAdminClient
{
    public Task<ApiResult<IReadOnlyList<UserSummary>>> GetUsersAsync() => GetAsync<UserSummary>("api/users");

    public Task<ApiResult<UserSummary>> CreateUserAsync(CreateUserRequest request) =>
        SendAsync<UserSummary>(HttpMethod.Post, "api/users", request);

    public Task<ApiResult<UserSummary>> UpdateUserAsync(Guid id, UpdateUserRequest request) =>
        SendAsync<UserSummary>(HttpMethod.Put, $"api/users/{id}", request);

    public Task<ApiResult<UserSummary>> SetUserStatusAsync(Guid id, bool isActive) =>
        SendAsync<UserSummary>(HttpMethod.Put, $"api/users/{id}/status", new SetUserStatusRequest(isActive));

    public Task<ApiResult> ResetPasswordAsync(Guid id, string newPassword) =>
        SendAsync(HttpMethod.Post, $"api/users/{id}/password", new ResetPasswordRequest(newPassword));

    public Task<ApiResult> SetUserRolesAsync(Guid id, IReadOnlyList<Guid> roleIds) =>
        SendAsync(HttpMethod.Put, $"api/users/{id}/roles", new SetUserRolesRequest(roleIds));

    public Task<ApiResult<IReadOnlyList<RoleReference>>> GetAssignableRolesAsync() => GetAsync<RoleReference>("api/users/assignable-roles");

    public Task<ApiResult<IReadOnlyList<RoleSummary>>> GetRolesAsync() => GetAsync<RoleSummary>("api/roles");

    public Task<ApiResult<RoleSummary>> CreateRoleAsync(string name) =>
        SendAsync<RoleSummary>(HttpMethod.Post, "api/roles", new CreateRoleRequest(name));

    public Task<ApiResult> SetRolePermissionsAsync(Guid id, IReadOnlyList<PermissionGrant> permissions) =>
        SendAsync(HttpMethod.Put, $"api/roles/{id}/permissions", new SetRolePermissionsRequest(permissions));

    public Task<ApiResult<IReadOnlyList<PermissionDefinition>>> GetPermissionCatalogAsync() =>
        GetAsync<PermissionDefinition>("api/permissions");

    public Task<ApiResult<IReadOnlyList<EffectivePermission>>> GetEffectivePermissionsAsync(Guid userId, Channels channel) =>
        GetAsync<EffectivePermission>($"api/users/{userId}/effective-permissions?channel={channel}");

    public Task<ApiResult> SetUserPermissionsAsync(Guid id, IReadOnlyList<UserPermissionGrant> permissions) =>
        SendAsync(HttpMethod.Put, $"api/users/{id}/permissions", new SetUserPermissionsRequest(permissions));

    public Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>> GetDevicesAsync() => GetAsync<RegisteredDeviceSummary>("api/devices");

    public Task<ApiResult<IReadOnlyList<UserReference>>> GetDeviceAssignableUsersAsync() => GetAsync<UserReference>("api/devices/assignable-users");

    public Task<ApiResult> ApproveDeviceAsync(Guid id, ApproveDeviceRequest request) =>
        SendAsync(HttpMethod.Post, $"api/devices/{id}/approve", request);

    public Task<ApiResult> RevokeDeviceAsync(Guid id) => SendAsync(HttpMethod.Post, $"api/devices/{id}/revoke", new { });

    private async Task<ApiResult<IReadOnlyList<T>>> GetAsync<T>(string url)
    {
        try
        {
            using var response = await http.GetAsync(url);
            return response.IsSuccessStatusCode
                ? ApiResult<IReadOnlyList<T>>.Success(await response.Content.ReadFromJsonAsync<List<T>>() ?? [])
                : ApiResult<IReadOnlyList<T>>.Failed(await ErrorsAsync(response));
        }
        catch (HttpRequestException)
        {
            return ApiResult<IReadOnlyList<T>>.Failed([ConnectionError]);
        }
    }

    private async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object body)
    {
        try
        {
            using var response = await SendRequestAsync(method, url, body);
            if (!response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Failed(await ErrorsAsync(response));
            }

            var value = await response.Content.ReadFromJsonAsync<T>();
            return value is null ? ApiResult<T>.Failed([ConnectionError]) : ApiResult<T>.Success(value);
        }
        catch (HttpRequestException)
        {
            return ApiResult<T>.Failed([ConnectionError]);
        }
    }

    private async Task<ApiResult> SendAsync(HttpMethod method, string url, object body)
    {
        try
        {
            using var response = await SendRequestAsync(method, url, body);
            return response.IsSuccessStatusCode ? ApiResult.Ok : ApiResult.Failed(await ErrorsAsync(response));
        }
        catch (HttpRequestException)
        {
            return ApiResult.Failed([ConnectionError]);
        }
    }

    private Task<HttpResponseMessage> SendRequestAsync(HttpMethod method, string url, object body) =>
        http.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, body.GetType()) });

    private const string ConnectionError = "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.";

    /// <summary>The API's Turkish validation messages when it sent them, otherwise a message for the status.</summary>
    private static async Task<List<string>> ErrorsAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            try
            {
                using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                if (document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                {
                    var messages = errors.EnumerateObject()
                        .SelectMany(field => field.Value.EnumerateArray())
                        .Select(message => message.GetString())
                        .OfType<string>()
                        .ToList();
                    if (messages.Count > 0)
                    {
                        return messages;
                    }
                }
            }
            catch (JsonException)
            {
                // Fall through to the generic message.
            }
        }

        return [response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.",
            HttpStatusCode.Forbidden => "Bu işlem için yetkiniz yok.",
            HttpStatusCode.NotFound => "Kayıt bulunamadı.",
            _ => "İşlem tamamlanamadı. Tekrar deneyin.",
        }];
    }
}
