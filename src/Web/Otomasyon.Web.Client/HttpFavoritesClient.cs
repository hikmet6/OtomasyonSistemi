using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Client;

/// <summary>The favorites API (issue 16b) over the browser's HTTP stack.</summary>
internal sealed class HttpFavoritesClient(HttpClient http) : IFavoritesClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<FavoritesResponse>> GetAsync() => api.GetAsync<FavoritesResponse>("api/me/favorites");

    public Task<ApiResult> AddAsync(FavoriteKind kind, string key) => api.SendAsync(HttpMethod.Put, Url(kind, key));

    public Task<ApiResult> RemoveAsync(FavoriteKind kind, string key) => api.DeleteAsync(Url(kind, key));

    private static string Url(FavoriteKind kind, string key) =>
        $"api/me/favorites/{FavoriteRules.RouteName(kind)}/{Uri.EscapeDataString(key)}";
}
