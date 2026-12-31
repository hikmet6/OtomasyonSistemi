using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Modules.Catalog;

/// <summary>The category tree with its attribute template (Özellik Şablonu); the rules live in <see cref="CategoryWriter"/>.</summary>
internal static class CategoryEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var categories = api.MapGroup("/categories");
        categories.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsView));

        var manage = categories.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.DefinitionsManage)).PublishesReferenceData();
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
    }

    /// <summary>Lists the categories by name; <c>q</c> keeps those whose folded name contains the folded text.</summary>
    private static async Task<IResult> ListAsync(string? q, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await ReadAsync(q, db, cancellationToken));

    /// <summary>The rows of the category list (the screen and the Excel export).</summary>
    internal static async Task<List<CategorySummary>> ReadAsync(string? q, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var categories = await DefinitionRules.NameContains(db.Categories.AsNoTracking(), q).Include(c => c.Attributes).OrderBy(c => c.Name).ToListAsync(cancellationToken);
        return categories.Select(ToSummary).ToList();
    }

    private static async Task<IResult> CreateAsync(SaveCategoryRequest request, CategoryWriter writer, CancellationToken cancellationToken) =>
        (await writer.CreateAsync(request, cancellationToken)).ToHttp(category => Results.Created($"/api/categories/{category.Id}", ToSummary(category)));

    private static async Task<IResult> UpdateAsync(Guid id, SaveCategoryRequest request, CategoryWriter writer, CancellationToken cancellationToken) =>
        (await writer.UpdateAsync(id, request, cancellationToken)).ToHttp(category => Results.Ok(ToSummary(category)));

    internal static CategorySummary ToSummary(Category c) =>
        new(c.Id, c.ParentId, c.Name, c.CodePrefix, c.TracksStorageCondition, c.TargetMonths, c.EquivalenceMode,
            [.. c.Attributes.OrderBy(a => a.SortOrder).Select(a => new AttributeDefinitionInfo(a.Id, a.Name, a.Unit, a.ValueType, a.IncludedInBaseCode, a.IsSearchable, a.SizeRole))],
            c.CodeScheme, c.AllowsLotNumber, c.RowVersion);
}
