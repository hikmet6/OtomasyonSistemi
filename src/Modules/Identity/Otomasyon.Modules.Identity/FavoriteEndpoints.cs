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

        // The count and the insert are one step, so two stars tapped at once on two devices cannot both pass at 23 (review
        // 16b M1): every add of a user takes the user's own row first and holds it to the end of the transaction. One row, and
        // not the range of the stars: that lock takes several keys, which two requests can hold in opposite order when a
        // star is written between them (deadlock 1205). What the user has is read after the lock, so it is the latest.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var owner = await db.Users
            .FromSql($"SELECT * FROM [identity].[AspNetUsers] WITH (UPDLOCK) WHERE [Id] = {userId}")
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
        if (owner.Count == 0)
        {
            return Results.Unauthorized();
        }

        var existing = await db.UserFavorites
            .AsNoTracking()
            .Where(f => f.UserId == userId && f.Kind == favoriteKind)
            .Select(f => f.Key)
            .ToListAsync(cancellationToken);
        if (existing.Contains(key, StringComparer.Ordinal))
        {
            return Results.Ok(new FavoriteItem(favoriteKind, key));
        }

        if (existing.Count >= FavoriteRules.MaxPerKind)
        {
            return ApiProblems.Validation("favorites", FavoriteRules.LimitMessage);
        }

        db.UserFavorites.Add(new UserFavorite { UserId = userId, Kind = favoriteKind, Key = key });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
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
