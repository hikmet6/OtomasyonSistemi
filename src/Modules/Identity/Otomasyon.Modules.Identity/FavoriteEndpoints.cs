using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// The signed-in user's favorites (issue 16b, K3): Favori Ekranlar and Favori Raporlar of the home page. Every signed-in
/// user may keep them; there is no permission of their own (the <c>/api</c> group already needs the login permission on
/// the request's channel), and each call reads and writes only the caller's own rows.
/// </summary>
internal static class FavoriteEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var favorites = api.MapGroup("/me/favorites");
        favorites.MapGet("/", ListAsync);
        favorites.MapPut("/{kind}/{key}", AddAsync);
        favorites.MapDelete("/{kind}/{key}", RemoveAsync);
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal principal, UserManager<AppUser> users, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        if (UserId(principal, users) is not { } userId)
        {
            return Results.Unauthorized();
        }

        var items = await db.UserFavorites
            .AsNoTracking()
            .Where(f => f.UserId == userId)
            .OrderBy(f => f.CreatedAt).ThenBy(f => f.Kind).ThenBy(f => f.Key)
            .Select(f => new FavoriteItem(f.Kind, f.Key))
            .ToListAsync(cancellationToken);
        return Results.Ok(new FavoritesResponse(items));
    }

    /// <summary>Adds a favorite; one already there is left as it is (idempotent), so only a new one counts against the limit.</summary>
    private static async Task<IResult> AddAsync(
        string kind, string key, ClaimsPrincipal principal, UserManager<AppUser> users, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        if (UserId(principal, users) is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (Invalid(kind, key, out var favoriteKind) is { } refused)
        {
            return refused;
        }

        var existing = await db.UserFavorites.Where(f => f.UserId == userId && f.Kind == favoriteKind).Select(f => f.Key).ToListAsync(cancellationToken);
        if (existing.Contains(key, StringComparer.Ordinal))
        {
            return Results.Ok(new FavoriteItem(favoriteKind, key));
        }

        if (existing.Count >= FavoriteRules.MaxPerKind)
        {
            return ApiProblems.Validation("favorites", FavoriteRules.LimitMessage);
        }

        db.UserFavorites.Add(new UserFavorite { UserId = userId, Kind = favoriteKind, Key = key });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The same star tapped on two devices at once: the other request wrote the row, which is what was asked.
            if (!await db.UserFavorites.AsNoTracking().AnyAsync(
                f => f.UserId == userId && f.Kind == favoriteKind && f.Key == key, cancellationToken))
            {
                throw;
            }
        }

        return Results.Ok(new FavoriteItem(favoriteKind, key));
    }

    /// <summary>Removes a favorite; one that is not there is not an error.</summary>
    private static async Task<IResult> RemoveAsync(
        string kind, string key, ClaimsPrincipal principal, UserManager<AppUser> users, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        if (UserId(principal, users) is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (Invalid(kind, key, out var favoriteKind) is { } refused)
        {
            return refused;
        }

        await db.UserFavorites.Where(f => f.UserId == userId && f.Kind == favoriteKind && f.Key == key).ExecuteDeleteAsync(cancellationToken);
        return Results.NoContent();
    }

    private static IResult? Invalid(string kind, string key, out FavoriteKind favoriteKind)
    {
        if (!FavoriteRules.TryParseRouteName(kind, out favoriteKind))
        {
            return ApiProblems.Validation("kind", FavoriteRules.InvalidKindMessage);
        }

        return FavoriteRules.IsValidKey(key) ? null : ApiProblems.Validation("key", FavoriteRules.InvalidKeyMessage);
    }

    private static Guid? UserId(ClaimsPrincipal principal, UserManager<AppUser> users) =>
        Guid.TryParse(users.GetUserId(principal), out var id) ? id : null;
}
