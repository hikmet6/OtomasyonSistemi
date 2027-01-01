using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog;

/// <summary>Stock cards (Stok Kartı) with their barcodes, alternative codes, units and per-location levels.</summary>
internal static class ProductEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var products = api.MapGroup("/products");
        var view = PermissionPolicy.For(CatalogPermissions.ProductsView);
        products.MapGet("/", SearchAsync).RequireAuthorization(view);
        products.MapGet("/{id:guid}", GetAsync).RequireAuthorization(view);

        var manage = products.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
    }

    /// <summary>
    /// Lists cards, passive ones included (each carries <c>isActive</c>). <c>q</c> matches the normalized full code,
    /// the internal code, the name (by its folded search key), an alternative code, a barcode, or (for a belt code such as
    /// <c>SPC 5244 Li</c>) the belt base code it reads into; a size query (<c>17x1350</c>) finds only the cards of the belts of that
    /// size. The other parameters filter by category, brand, base code and parse status (<c>parseStatus=2</c>: the Belirsiz cards).
    /// This is the management list (Ürün Kartları); the search screen uses <c>GET /api/search</c> (issue 08), whose text group
    /// matches as this list does.
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string? q, Guid? categoryId, Guid? brandId, Guid? baseCodeId, ParseStatus? parseStatus,
        ClaimsPrincipal user, IAuthorizationService authorization, CatalogDbContext db, BeltSearch beltSearch, CancellationToken cancellationToken)
    {
        var query = await QueryAsync(q, categoryId, brandId, baseCodeId, parseStatus, db, beltSearch, cancellationToken);
        if (query is null)
        {
            return Results.Ok(Array.Empty<ProductSummary>());
        }

        var found = await query.Take(ProductRules.ListCount).ToListAsync(cancellationToken);
        var showPrice = await CanSeePriceAsync(user, authorization);
        return Results.Ok(found.Select(p => ToSummary(p, showPrice)).ToList());
    }

    /// <summary>The card list's query, ordered (the screen takes the first page; the Excel export pages through it); null finds nothing.</summary>
    internal static async Task<IQueryable<Product>?> QueryAsync(
        string? q, Guid? categoryId, Guid? brandId, Guid? baseCodeId, ParseStatus? parseStatus, CatalogDbContext db, BeltSearch beltSearch,
        CancellationToken cancellationToken)
    {
        IQueryable<Product> query = WithChildren(db.Products.AsNoTracking());
        if (categoryId is { } category)
        {
            query = query.Where(p => p.CategoryId == category);
        }

        if (brandId is { } brand)
        {
            query = query.Where(p => p.BrandId == brand);
        }

        if (baseCodeId is { } baseCode)
        {
            query = query.Where(p => p.BaseCodeId == baseCode);
        }

        if (parseStatus is { } status)
        {
            query = query.Where(p => p.ParseStatus == status);
        }

        var text = q?.Trim() ?? string.Empty;
        var belt = await beltSearch.FindAsync(text, cancellationToken);
        if (belt is { IsSizeQuery: true })
        {
            // A size query is no code text: every spelling of it (17x1350, 17*1350, 17×1350) gives the same cards.
            var sizeIds = belt.BaseCodeIds;
            query = query.Where(p => p.BaseCodeId != null && sizeIds.Contains(p.BaseCodeId.Value));
        }
        else if (text.Length > 0)
        {
            var normalized = CodeNormalizer.Normalize(text);
            var upper = CodeNormalizer.UpperTrimmed(text);
            var folded = SearchText.Fold(text);
            if (folded.Length == 0)
            {
                // Only marks or invisible characters: nothing to look for, rather than every card.
                return null;
            }

            var hasCode = normalized.Length > 0;
            var hasBelt = belt is not null;
            var beltIds = belt?.BaseCodeIds ?? db.BeltSpecs.Where(_ => false).Select(s => s.BaseCodeId);

            // A size no V profile has (100*300) is text, found in every spelling of its separator and its blanks.
            var size = BeltSearch.SizeText(text) ?? string.Empty;
            var sizeCode = CodeNormalizer.Normalize(size);
            var hasSize = size.Length > 0;
            query = query.Where(p =>
                (hasCode && p.NormalizedDesignation.Contains(normalized))
                || p.InternalCode.Contains(upper)
                || p.NameSearchKey.Contains(folded)
                || p.Barcodes.Any(b => b.Barcode == text)
                || (hasCode && p.AltCodes.Any(a => a.NormalizedCode.Contains(normalized)))
                || (hasBelt && p.BaseCodeId != null && beltIds.Contains(p.BaseCodeId.Value))
                || (hasSize && p.NameSearchKey.Replace(" ", "").Replace("*", "X").Replace("×", "X").Contains(size))
                || (hasSize && p.NormalizedDesignation.Replace("*", "X").Replace("×", "X").Contains(sizeCode)));
        }

        return query.OrderBy(p => p.Designation).ThenBy(p => p.InternalCode);
    }

    private static async Task<IResult> GetAsync(
        Guid id, ClaimsPrincipal user, IAuthorizationService authorization, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var product = await WithChildren(db.Products.AsNoTracking()).SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        return product is null ? Results.NotFound() : Results.Ok(ToSummary(product, await CanSeePriceAsync(user, authorization)));
    }

    /// <summary>
    /// A new card (201). A form with a key makes one card however often it comes: once that card is there, the answer is the card as it
    /// stands now (200). The same form sent twice at once meets its own card anywhere in the writing (its barcode in the checks, a unique
    /// index, the primary key), so whatever refuses it, the card of its key is looked for again before the refusal is passed on.
    /// </summary>
    private static async Task<IResult> CreateAsync(
        SaveProductRequest request, ClaimsPrincipal user, IAuthorizationService authorization, ProductWriter writer, CatalogDbContext db,
        ICompanyDirectory company, CancellationToken cancellationToken)
    {
        if (ProductRules.CheckKey(request.IdempotencyKey) is { } wrong)
        {
            return wrong.ToHttp();
        }

        var showPrice = await CanSeePriceAsync(user, authorization);
        Guid? id = request.IdempotencyKey is { } key ? ProductRules.IdOf(await company.GetCompanyIdAsync(cancellationToken), key) : null;
        if (await MadeBeforeAsync(db, id, showPrice, cancellationToken) is { } before)
        {
            return before;
        }

        WriteResult<Product> written;
        try
        {
            written = await writer.CreateAsync(request, showPrice, cancellationToken, id);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            if (await MadeBeforeAsync(db, id, showPrice, cancellationToken) is { } winner)
            {
                return winner;
            }

            throw;
        }

        if (written.Error is not null && await MadeBeforeAsync(db, id, showPrice, cancellationToken) is { } own)
        {
            return own;
        }

        return written.ToHttp(product => Results.Created($"/api/products/{product.Id}", ToSummary(product, showPrice)));
    }

    /// <summary>
    /// The answer of a form whose card is there already; null without a key or a card. Read without tracking: after a failed save the
    /// context still holds the card that was not written, and a tracking query would give that one back.
    /// </summary>
    private static async Task<IResult?> MadeBeforeAsync(CatalogDbContext db, Guid? id, bool showPrice, CancellationToken cancellationToken) =>
        id is { } made && await WithChildren(db.Products.AsNoTracking()).SingleOrDefaultAsync(p => p.Id == made, cancellationToken) is { } product
            ? Results.Ok(ToSummary(product, showPrice))
            : null;

    private static async Task<IResult> UpdateAsync(
        Guid id, SaveProductRequest request, ClaimsPrincipal user, IAuthorizationService authorization, ProductWriter writer,
        CancellationToken cancellationToken)
    {
        var showPrice = await CanSeePriceAsync(user, authorization);
        return (await writer.UpdateAsync(id, request, showPrice, cancellationToken)).ToHttp(product => Results.Ok(ToSummary(product, showPrice)));
    }

    private static IQueryable<Product> WithChildren(IQueryable<Product> products) => ProductWriter.WithChildren(products);

    /// <summary>Whether the caller may see list prices; without the permission the price fields come back null.</summary>
    private static async Task<bool> CanSeePriceAsync(ClaimsPrincipal user, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(user, PermissionPolicy.For(CatalogPermissions.PriceView))).Succeeded;

    private static ProductSummary ToSummary(Product p, bool showPrice) =>
        new(p.Id, p.InternalCode, p.CategoryId, p.BaseCodeId, p.BrandId, p.Designation, p.NormalizedDesignation, p.Name, p.UnitId,
            p.TrackingType, p.PreferredSupplierId, showPrice ? p.ListPrice : null, showPrice ? p.Currency : null, p.Note, p.IsActive,
            [.. p.Barcodes.Select(b => b.Barcode).Order(StringComparer.Ordinal)],
            [.. p.AltCodes.OrderBy(a => a.Kind).ThenBy(a => a.Code, StringComparer.Ordinal).Select(a => new AltCode(a.Code, a.Kind))],
            [.. p.Units.OrderBy(u => u.UnitId).Select(u => new ProductUnit(u.UnitId, u.Factor))],
            [.. p.LocationLevels.OrderBy(l => l.BranchId).Select(l => new LocationLevel(l.BranchId, l.Min, l.Max))],
            p.CreatedAt, p.UpdatedAt, p.RowVersion, p.EquivalenceKey, p.ParseStatus,
            [.. p.Affixes.OrderBy(a => a.Ordinal).Select(a => new ProductAffixInfo(
                a.Token, a.Position, a.AffixDefinitionId is not null, AffixDefinition.SplitClasses(a.ClassCodes), a.Effect))]);
}
