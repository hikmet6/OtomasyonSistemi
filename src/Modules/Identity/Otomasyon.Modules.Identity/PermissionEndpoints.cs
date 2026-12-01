using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

internal static class PermissionEndpoints
{
    /// <summary>
    /// The catalog feeds the permission tree on the role and user screens. It only names and describes
    /// permissions, so any signed-in user may read it; the screens need it to show Turkish names.
    /// </summary>
    public static void Map(IEndpointRouteBuilder api) => api.MapGet("/permissions", CatalogAsync);

    private static async Task<IResult> CatalogAsync(IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var catalog = await db.Permissions
            .OrderBy(p => p.Module).ThenBy(p => p.Feature).ThenBy(p => p.Action)
            .Select(p => new PermissionDefinition(p.Key, p.Module, p.Feature, p.Action, p.Description))
            .ToListAsync(cancellationToken);
        return Results.Ok(catalog);
    }
}
