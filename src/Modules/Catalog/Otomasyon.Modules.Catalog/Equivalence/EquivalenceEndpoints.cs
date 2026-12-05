using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>The equivalence engine's own endpoints under <c>/api/equivalence</c>.</summary>
internal static class EquivalenceEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var equivalence = api.MapGroup("/equivalence");
        var view = PermissionPolicy.For(CatalogPermissions.EquivalenceView);
        var manage = PermissionPolicy.For(CatalogPermissions.EquivalenceManage);

        equivalence.MapGet("/status", StatusAsync).RequireAuthorization(view);
        equivalence.MapPost("/recompute", RecomputeAsync).RequireAuthorization(manage);
        equivalence.MapGet("/default-groups", () => Results.Ok(EquivalenceDefaultsLoader.Groups())).RequireAuthorization(view);
        equivalence.MapPost("/load-defaults", LoadDefaultsAsync).RequireAuthorization(manage);
    }

    /// <summary>The status; an undefined affix counts once per root category, position and text (the Tanımsız Ekler queue).</summary>
    public static async Task<EquivalenceStatus> ReadStatusAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        var version = await db.EquivalenceStates.AsNoTracking().Where(s => s.Id == EquivalenceState.SingleId).Select(s => s.Version).SingleAsync(cancellationToken);
        var pending = await EquivalenceVersions.Pending(db).CountAsync(cancellationToken);
        var undefined = await db.ProductAffixes.Where(a => a.AffixDefinitionId == null)
            .Join(db.Products, a => a.ProductId, p => p.Id, (a, p) => new { p.EquivalenceRootCategoryId, a.Position, a.Token })
            .Distinct()
            .CountAsync(cancellationToken);
        var ambiguous = await db.Products.CountAsync(
            p => p.ParseStatus == ParseStatus.Ambiguous && !p.Affixes.Any(a => a.AffixDefinitionId == null), cancellationToken);
        return new(version, pending, undefined, ambiguous);
    }

    private static async Task<IResult> StatusAsync(CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await ReadStatusAsync(db, cancellationToken));

    /// <summary>Raises the version for every card; the background service re-keys them all.</summary>
    private static async Task<IResult> RecomputeAsync(CatalogDbContext db, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        await versions.SaveAndRaiseAsync(() => Task.FromResult<WriteError?>(null), null, cancellationToken);
        return Results.Ok(await ReadStatusAsync(db, cancellationToken));
    }

    private static async Task<IResult> LoadDefaultsAsync(
        LoadEquivalenceDefaultsRequest request, ClaimsPrincipal user, IAuthorizationService authorization, EquivalenceDefaultsLoader loader,
        CancellationToken cancellationToken)
    {
        var mayOpenCategories = (await authorization.AuthorizeAsync(user, PermissionPolicy.For(CatalogPermissions.DefinitionsManage))).Succeeded;
        return (await loader.LoadAsync(request, mayOpenCategories, cancellationToken)).ToHttp(Results.Ok);
    }
}
