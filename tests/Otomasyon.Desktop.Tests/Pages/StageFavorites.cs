using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>The favorites of one person on a server of our own. <see cref="Refusal"/> is what it answers instead, while it is set.</summary>
internal sealed class StageFavorites(params FavoriteItem[] stored) : IFavoritesClient
{
    public List<FavoriteItem> Stored { get; } = [.. stored];

    public string? Refusal { get; set; }

    public Task<ApiResult<FavoritesResponse>> GetAsync() => Task.FromResult(
        Refusal is { } refusal ? ApiResult<FavoritesResponse>.Failed([refusal]) : ApiResult<FavoritesResponse>.Success(new([.. Stored])));

    public Task<ApiResult> AddAsync(FavoriteKind kind, string key) => AnswerAsync(() => Stored.Add(new(kind, key)));

    public Task<ApiResult> RemoveAsync(FavoriteKind kind, string key) => AnswerAsync(() => Stored.Remove(new(kind, key)));

    private Task<ApiResult> AnswerAsync(Action change)
    {
        if (Refusal is { } refusal)
        {
            return Task.FromResult(ApiResult.Failed([refusal]));
        }

        change();
        return Task.FromResult(ApiResult.Ok);
    }
}
