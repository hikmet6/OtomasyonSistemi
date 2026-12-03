using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Catalog.Contracts;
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

        equivalence.MapGet("/default-groups", () => Results.Ok(EquivalenceDefaultsLoader.Groups())).RequireAuthorization(view);
        equivalence.MapPost("/load-defaults", LoadDefaultsAsync).RequireAuthorization(manage);
    }

    private static async Task<IResult> LoadDefaultsAsync(
        LoadEquivalenceDefaultsRequest request, EquivalenceDefaultsLoader loader, CancellationToken cancellationToken) =>
        (await loader.LoadAsync(request, cancellationToken)).ToHttp(Results.Ok);
}
