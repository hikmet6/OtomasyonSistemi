using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Web.Ui.Favorites;

/// <summary>
/// The stars of the home tiles and the favorite panels (issue 16b, K4), shared by every screen of the session. The list is
/// read once per signed-in user (a browser tab keeps its services across sign-outs, so another user reloads it). A tap
/// changes the star at once and asks the server; a refusal puts it back and hands over the server's message (the limit of
/// 24, a lost connection). A second tap on a star whose call is on its way is ignored.
/// </summary>
public sealed class FavoritesState(IFavoritesClient client)
{
    private readonly HashSet<(FavoriteKind Kind, string Key)> busy = [];
    private List<FavoriteItem> items = [];
    private string? owner;
    private Task? loading;

    /// <summary>Raised whenever the stars change: a load, a tap and its outcome.</summary>
    public event Action? Changed;

    /// <summary>The favorites in the order added.</summary>
    public IReadOnlyList<FavoriteItem> Items => items;

    /// <summary>The list was read; until then an empty one says nothing.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Why the list could not be read; null once it was. The next <see cref="EnsureLoadedAsync"/> tries again.</summary>
    public string? LoadError { get; private set; }

    /// <summary>Reads the favorites of <paramref name="user"/> unless they are already read; callers at once share one read.</summary>
    public Task EnsureLoadedAsync(string user)
    {
        if (user != owner)
        {
            owner = user;
            items = [];
            busy.Clear();
            IsLoaded = false;
            loading = null;
        }

        if (IsLoaded)
        {
            return Task.CompletedTask;
        }

        if (loading is null || loading.IsCompleted)
        {
            loading = LoadAsync(user);
        }

        return loading;
    }

    public bool IsFavorite(ScreenEntry entry) => Contains(FavoriteLists.KindOf(entry), entry.Key);

    /// <summary>Whether the star's call is on its way; the star is disabled meanwhile.</summary>
    public bool IsBusy(ScreenEntry entry) => busy.Contains((FavoriteLists.KindOf(entry), entry.Key));

    /// <summary>Adds or removes the entry's star; null when it worked (or the tap was ignored), else the message to show.</summary>
    public async Task<string?> ToggleAsync(ScreenEntry entry)
    {
        var kind = FavoriteLists.KindOf(entry);
        var item = new FavoriteItem(kind, entry.Key);
        if (!busy.Add((kind, entry.Key)))
        {
            return null;
        }

        var before = items;
        var adding = !Contains(kind, entry.Key);
        var who = owner;
        items = adding ? [.. items, item] : [.. items.Where(i => i != item)];
        Changed?.Invoke();

        ApiResult result;
        try
        {
            result = adding ? await client.AddAsync(kind, entry.Key) : await client.RemoveAsync(kind, entry.Key);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A call that broke without an answer is a failed one: the star goes back (fix round N-4).
            result = ApiResult.Failed([FavoriteLists.SaveFailed]);
        }
        finally
        {
            // Whatever happened, the star is tappable again (review 16b N5).
            busy.Remove((kind, entry.Key));
        }

        if (who != owner)
        {
            // Another user signed in meanwhile: their list is not this tap's to change.
            return null;
        }

        if (!result.Succeeded)
        {
            // Put back what stood before this tap; another star's tap meanwhile keeps its own change.
            items = adding ? [.. items.Where(i => i != item)] : Restore(before, item);
        }

        Changed?.Invoke();
        return result.Succeeded ? null : result.ErrorText;
    }

    /// <summary>
    /// Removes favorites the panels cannot show (<see cref="FavoriteLists.Hidden"/>), one call each; null when all went,
    /// else the first message. One the server keeps stays in the list (browser check B-8).
    /// </summary>
    public async Task<string?> RemoveAllAsync(IReadOnlyList<FavoriteItem> favorites)
    {
        var who = owner;
        string? error = null;
        foreach (var favorite in favorites)
        {
            ApiResult result;
            try
            {
                result = await client.RemoveAsync(favorite.Kind, favorite.Key);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                result = ApiResult.Failed([FavoriteLists.SaveFailed]);
            }

            if (who != owner)
            {
                return null;
            }

            if (result.Succeeded)
            {
                items = [.. items.Where(i => i != favorite)];
            }
            else
            {
                error ??= result.ErrorText;
            }
        }

        Changed?.Invoke();
        return error;
    }

    private List<FavoriteItem> Restore(List<FavoriteItem> before, FavoriteItem item)
    {
        var restored = new List<FavoriteItem>(items);
        var place = before.IndexOf(item);
        restored.Insert(Math.Clamp(place, 0, restored.Count), item);
        return restored;
    }

    private bool Contains(FavoriteKind kind, string key) => items.Any(i => i.Kind == kind && i.Key == key);

    private async Task LoadAsync(string user)
    {
        var result = await client.GetAsync();
        if (user != owner)
        {
            return;
        }

        loading = null;
        IsLoaded = result.Succeeded;
        LoadError = result.Succeeded ? null : result.ErrorText;
        items = result.Succeeded ? [.. result.Value!.Items] : [];
        Changed?.Invoke();
    }
}
