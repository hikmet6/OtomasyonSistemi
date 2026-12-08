using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>
/// Ürün Ara (issue 08): the layered search and the identifier lookup of a scanned code, both over the in-memory index
/// (no catalog SQL). The stock comes from the stock module in one call; prices and stock only with their permissions.
/// </summary>
internal static class SearchEndpoints
{
    public const string NotReady = "Arama dizini hazırlanıyor; birkaç saniye sonra yeniden deneyin.";
    public const string UnknownBranch = "Böyle bir lokasyon yok.";
    public const string NoBranchAccess = "Bu lokasyonu görme yetkiniz yok.";
    public const string UnknownCategory = "Böyle bir kategori yok.";
    public const string UnknownBrand = "Böyle bir marka yok.";

    /// <summary>How long a search waits for the first build of the index before it answers 503.</summary>
    public static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(15);

    public static void Map(IEndpointRouteBuilder api)
    {
        var search = api.MapGroup("/search").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsView));
        search.MapGet("/", SearchAsync);
        search.MapGet("/resolve", ResolveAsync);
    }

    /// <summary>
    /// The layered search. <c>q</c> is the text; <c>branchId</c> the location whose stock sorts first (none: stock
    /// anywhere sorts first); <c>categoryId</c>, <c>brandId</c> and <c>classes</c> (repeated) narrow the answer;
    /// <c>bore</c>, <c>outer</c>, <c>width</c> list by size without text; <c>layer</c> (with <c>group</c>), <c>skip</c>
    /// and <c>take</c> page one layer. An unknown id is 400, a location the caller may not see 403.
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string? q,
        Guid? branchId,
        Guid? categoryId,
        Guid? brandId,
        [FromQuery] string[]? classes,
        decimal? bore,
        decimal? outer,
        decimal? width,
        SearchLayer? layer,
        int? group,
        int? skip,
        int? take,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        ICatalogSearchIndex index,
        IStockAvailability stock,
        IBranchDirectory branches,
        IBranchAccess access,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        if (!await index.WaitReadyAsync(ReadyWait, cancellationToken))
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: NotReady);
        }

        if (branchId is { } branch)
        {
            if (!await branches.ExistsAsync(branch, cancellationToken))
            {
                return ApiProblems.Validation("branchId", UnknownBranch);
            }

            if (!await access.CanViewAsync(currentUser.UserId ?? Guid.Empty, branch, cancellationToken))
            {
                return ApiProblems.Forbidden(NoBranchAccess);
            }
        }

        var (knownCategory, knownBrand) = index.Read(data => (
            categoryId is not { } c || data.Categories.ContainsKey(c),
            brandId is not { } b || data.Brands.ContainsKey(b)));
        if (!knownCategory)
        {
            return ApiProblems.Validation("categoryId", UnknownCategory);
        }

        if (!knownBrand)
        {
            return ApiProblems.Validation("brandId", UnknownBrand);
        }

        var viewer = new SearchViewer(
            await PermittedAsync(user, authorization, InventoryPermissions.StockView),
            await PermittedAsync(user, authorization, CatalogPermissions.PriceView));
        var request = new SearchRequest(
            q, branchId, categoryId, brandId, classes is { Length: > 0 } ? classes : null, bore, outer, width, layer, group,
            skip ?? 0, take ?? SearchEngine.DefaultTake);
        return Results.Ok(await SearchEngine.SearchAsync(request, viewer, index, stock, cancellationToken));
    }

    /// <summary>
    /// What a scanned or typed code names: a barcode, an internal code or an alternative code (the first kind that names a
    /// card), or a bin label (<c>B:LOKASYON:RAF</c>), which <c>GET /api/bins/resolve</c> then looks up.
    /// </summary>
    private static async Task<IResult> ResolveAsync(string? code, ICatalogSearchIndex index, CancellationToken cancellationToken)
    {
        var text = code?.Trim() ?? string.Empty;
        if (IdentifierKeys.TryBinLabel(text, out var branchCode, out var binCode))
        {
            return Results.Ok(new SearchResolveResult(SearchResolveKind.Bin, null, [], branchCode, binCode));
        }

        if (!await index.WaitReadyAsync(ReadyWait, cancellationToken))
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: NotReady);
        }

        return Results.Ok(index.Read(data => Resolve(data, text)));
    }

    internal static SearchResolveResult Resolve(SearchIndexData data, string text)
    {
        if (text.Length == 0)
        {
            return new SearchResolveResult(SearchResolveKind.None, null, [], null, null);
        }

        if (data.ByBarcode(IdentifierKeys.Barcode(text)) is { } barcode)
        {
            return new SearchResolveResult(SearchResolveKind.Product, SearchMatch.Barcode, [barcode], null, null);
        }

        if (data.ByInternalCode(IdentifierKeys.InternalCode(text)) is { } internalCode)
        {
            return new SearchResolveResult(SearchResolveKind.Product, SearchMatch.InternalCode, [internalCode], null, null);
        }

        // A full code as written is searched, not resolved, even when it is also an alternative code (review 08 M4).
        var alt = SearchEngine.AltCodeCards(data, text);
        return alt.Count switch
        {
            0 => new SearchResolveResult(SearchResolveKind.None, null, [], null, null),
            1 => new SearchResolveResult(SearchResolveKind.Product, SearchMatch.AltCode, [.. alt], null, null),
            _ => new SearchResolveResult(
                SearchResolveKind.Products, SearchMatch.AltCode, [.. alt.Select(data.Card).OfType<CardRow>().OrderBy(c => c.InternalCode, StringComparer.Ordinal).Select(c => c.Id)], null, null),
        };
    }

    private static async Task<bool> PermittedAsync(ClaimsPrincipal user, IAuthorizationService authorization, string permission) =>
        (await authorization.AuthorizeAsync(user, PermissionPolicy.For(permission))).Succeeded;
}
