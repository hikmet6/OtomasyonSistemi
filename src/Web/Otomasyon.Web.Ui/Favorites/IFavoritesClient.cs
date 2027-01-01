using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Favorites;

/// <summary>
/// The signed-in user's favorites (issue 16b, <c>/api/me/favorites</c>). Otomasyon.Web.Http implements it over HTTP for
/// every host. Every call returns a result instead of throwing.
/// </summary>
public interface IFavoritesClient
{
    Task<ApiResult<FavoritesResponse>> GetAsync();

    Task<ApiResult> AddAsync(FavoriteKind kind, string key);

    Task<ApiResult> RemoveAsync(FavoriteKind kind, string key);
}
