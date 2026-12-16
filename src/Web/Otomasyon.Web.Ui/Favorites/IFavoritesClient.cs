using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Favorites;

/// <summary>
/// The signed-in user's favorites (issue 16b, <c>/api/me/favorites</c>). The web client implements it over HTTP; the future
/// desktop app supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface IFavoritesClient
{
    Task<ApiResult<FavoritesResponse>> GetAsync();

    Task<ApiResult> AddAsync(FavoriteKind kind, string key);

    Task<ApiResult> RemoveAsync(FavoriteKind kind, string key);
}
