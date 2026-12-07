using System.Data.SqlTypes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// Card exceptions (Kart İstisnaları) and equivalence groups (Eşdeğer Grupları). Both are read when a card's
/// equivalents are asked for, so they change no key and raise no version.
/// </summary>
internal static class EquivalenceExceptionEndpoints
{
    private static readonly ApiProblems.UniqueIndex DuplicateOverride =
        new("IX_EquivalenceOverrides_ProductAId_ProductBId", "productBId", "Bu iki kart arasında zaten bir istisna var.");

    private static readonly ApiProblems.UniqueIndex DuplicateGroup =
        new("IX_EquivalenceGroups_CompanyId_NameSearchKey", "name", "Bu adla bir eşdeğer grubu zaten var.");

    private const string StaleGroupMessage = "Grup siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var equivalence = api.MapGroup("/equivalence");
        var view = PermissionPolicy.For(CatalogPermissions.EquivalenceView);
        var manage = PermissionPolicy.For(CatalogPermissions.EquivalenceExceptionsManage);

        equivalence.MapGet("/overrides", OverridesAsync).RequireAuthorization(view);
        equivalence.MapPost("/overrides", CreateOverrideAsync).RequireAuthorization(manage);
        equivalence.MapPut("/overrides/{id:guid}", UpdateOverrideAsync).RequireAuthorization(manage);
        equivalence.MapDelete("/overrides/{id:guid}", DeleteOverrideAsync).RequireAuthorization(manage);

        equivalence.MapGet("/groups", GroupsAsync).RequireAuthorization(view);
        equivalence.MapGet("/groups/{id:guid}/members", MembersAsync).RequireAuthorization(view);
        equivalence.MapPost("/groups", CreateGroupAsync).RequireAuthorization(manage);
        equivalence.MapPut("/groups/{id:guid}", UpdateGroupAsync).RequireAuthorization(manage);
        equivalence.MapDelete("/groups/{id:guid}", DeleteGroupAsync).RequireAuthorization(manage);
        equivalence.MapPut("/groups/{id:guid}/members", SetMembersAsync).RequireAuthorization(manage);
    }

    private static async Task<IResult> OverridesAsync(Guid? productId, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var rows = db.EquivalenceOverrides.AsNoTracking();
        if (productId is { } id)
        {
            rows = rows.Where(o => o.ProductAId == id || o.ProductBId == id);
        }

        var list = await rows.OrderByDescending(o => o.CreatedAt).Take(EquivalenceRules.ListCount).ToListAsync(cancellationToken);
        return Results.Ok(await OverrideSummariesAsync(list, db, cancellationToken));
    }

    private static async Task<IResult> CreateOverrideAsync(
        SaveEquivalenceOverrideRequest request, CatalogDbContext db, ICompanyDirectory company, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var pair = new EquivalenceOverride { Id = Guid.CreateVersion7() };
        if (await ApplyOverrideAsync(request, pair, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        pair.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.EquivalenceOverrides.Add(pair);
        if (await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateOverride) is { } saveProblem)
        {
            return saveProblem;
        }

        await feed.DefinitionsChangedAsync();
        return Results.Created($"/api/equivalence/overrides/{pair.Id}", (await OverrideSummariesAsync([pair], db, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateOverrideAsync(
        Guid id, SaveEquivalenceOverrideRequest request, CatalogDbContext db, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var pair = await db.EquivalenceOverrides.SingleOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (pair is null)
        {
            return Results.NotFound();
        }

        if (await ApplyOverrideAsync(request, pair, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateOverride) is { } saveProblem)
        {
            return saveProblem;
        }

        await feed.DefinitionsChangedAsync();
        return Results.Ok((await OverrideSummariesAsync([pair], db, cancellationToken))[0]);
    }

    private static async Task<IResult> DeleteOverrideAsync(Guid id, CatalogDbContext db, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        if (await db.EquivalenceOverrides.Where(o => o.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return Results.NotFound();
        }

        await feed.DefinitionsChangedAsync();
        return Results.NoContent();
    }

    private static async Task<IResult?> ApplyOverrideAsync(
        SaveEquivalenceOverrideRequest request, EquivalenceOverride pair, CatalogDbContext db, CancellationToken cancellationToken)
    {
        if (request.ProductAId == request.ProductBId)
        {
            return ApiProblems.Validation("productBId", "Bir kart kendisiyle istisna olamaz.");
        }

        var ids = new[] { request.ProductAId, request.ProductBId };
        var found = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(cancellationToken);
        foreach (var (field, id) in new[] { ("productAId", request.ProductAId), ("productBId", request.ProductBId) })
        {
            if (!found.Contains(id))
            {
                return ApiProblems.Validation(field, "Stok kartı bulunamadı.");
            }
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return ApiProblems.Validation("kind", "Tür Eşdeğer, Değil ya da Koşullu olmalı.");
        }

        var note = EquivalenceTableEndpoints.Note(request.Note, out var noteProblem);
        if (noteProblem is not null)
        {
            return noteProblem;
        }

        // The pair is stored in the database's order of the two ids (the check constraint compares them as SQL Server does).
        (pair.ProductAId, pair.ProductBId) = new SqlGuid(request.ProductAId).CompareTo(new SqlGuid(request.ProductBId)) < 0
            ? (request.ProductAId, request.ProductBId)
            : (request.ProductBId, request.ProductAId);
        pair.Kind = request.Kind;
        pair.Note = note;
        return null;
    }

    private static async Task<IResult> GroupsAsync(string? q, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var rows = db.EquivalenceGroups.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var key = SearchText.Fold(q, EquivalenceRules.GroupNameLength);
            rows = rows.Where(g => g.NameSearchKey.Contains(key));
        }

        var list = await rows.OrderBy(g => g.Name).Take(EquivalenceRules.ListCount).ToListAsync(cancellationToken);
        return Results.Ok(await GroupSummariesAsync(list, db, cancellationToken));
    }

    private static async Task<IResult> MembersAsync(Guid id, CatalogDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.EquivalenceGroups.AnyAsync(g => g.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        return Results.Ok(await EquivalentRows.QueryAsync(db.Products.Where(p => p.EquivalenceGroupId == id), null, EquivalenceRules.ListCount, cancellationToken));
    }

    private static async Task<IResult> CreateGroupAsync(
        SaveEquivalenceGroupRequest request, CatalogDbContext db, ICompanyDirectory company, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var group = new EquivalenceGroup { Id = Guid.CreateVersion7() };
        if (ApplyGroup(request, group) is { } problem)
        {
            return problem;
        }

        group.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.EquivalenceGroups.Add(group);
        if (await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateGroup) is { } saveProblem)
        {
            return saveProblem;
        }

        await feed.DefinitionsChangedAsync();
        return Results.Created($"/api/equivalence/groups/{group.Id}", (await GroupSummariesAsync([group], db, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateGroupAsync(
        Guid id, SaveEquivalenceGroupRequest request, CatalogDbContext db, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var group = await db.EquivalenceGroups.SingleOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group is null)
        {
            return Results.NotFound();
        }

        if (ApplyGroup(request, group) is { } problem)
        {
            return problem;
        }

        db.Entry(group).State = EntityState.Modified;
        if (request.RowVersion is { } version)
        {
            db.Entry(group).Property(g => g.RowVersion).OriginalValue = version;
        }

        try
        {
            if (await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateGroup) is { } saveProblem)
            {
                return saveProblem;
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleGroupMessage);
        }

        await feed.DefinitionsChangedAsync();
        return Results.Ok((await GroupSummariesAsync([group], db, cancellationToken))[0]);
    }

    /// <summary>Deletes a group; its cards leave it (the foreign key sets their group to none).</summary>
    private static async Task<IResult> DeleteGroupAsync(Guid id, CatalogDbContext db, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Products.Where(p => p.EquivalenceGroupId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.EquivalenceGroupId, (Guid?)null), cancellationToken);
        if (await db.EquivalenceGroups.Where(g => g.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return Results.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        await feed.DefinitionsChangedAsync();
        return Results.NoContent();
    }

    /// <summary>
    /// Replaces the members. Only cards of a category kept by hand (Elle, on the card's category or above it) may join:
    /// the other cards are matched by their key. A card in another group must leave it there first.
    /// </summary>
    private static async Task<IResult> SetMembersAsync(
        Guid id, SetEquivalenceGroupMembersRequest request, CatalogDbContext db, EquivalenceSnapshots snapshots, ICatalogChangeFeed feed,
        CancellationToken cancellationToken)
    {
        var group = await db.EquivalenceGroups.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group is null)
        {
            return Results.NotFound();
        }

        var ids = (request.ProductIds ?? []).Distinct().ToList();
        if (ids.Count > EquivalenceRules.ListCount)
        {
            return ApiProblems.Validation("productIds", $"Bir grupta en çok {EquivalenceRules.ListCount} kart olabilir.");
        }

        var cards = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.InternalCode, p.CategoryId, p.EquivalenceGroupId }).ToListAsync(cancellationToken);
        if (cards.Count != ids.Count)
        {
            return ApiProblems.Validation("productIds", "Stok kartlarından biri bulunamadı.");
        }

        var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        if (cards.FirstOrDefault(c => dictionary.Category(c.CategoryId) is null || !dictionary.IsManual(c.CategoryId)) is { } automatic)
        {
            return ApiProblems.Validation(
                "productIds", $"{automatic.InternalCode} kartının kategorisi eşdeğerliği otomatik buluyor; gruba yalnızca Elle kategorilerin kartları girer.");
        }

        if (cards.FirstOrDefault(c => c.EquivalenceGroupId is { } other && other != id) is { } elsewhere)
        {
            var other = await db.EquivalenceGroups.AsNoTracking().Where(g => g.Id == elsewhere.EquivalenceGroupId).Select(g => g.Name).SingleAsync(cancellationToken);
            return ApiProblems.Validation("productIds", $"{elsewhere.InternalCode} kartı \"{other}\" grubunda; önce oradan çıkarın.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Products.Where(p => p.EquivalenceGroupId == id && !ids.Contains(p.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.EquivalenceGroupId, (Guid?)null), cancellationToken);
        await db.Products.Where(p => ids.Contains(p.Id)).ExecuteUpdateAsync(s => s.SetProperty(p => p.EquivalenceGroupId, id), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await feed.DefinitionsChangedAsync();
        return Results.Ok(await EquivalentRows.QueryAsync(db.Products.Where(p => p.EquivalenceGroupId == id), null, EquivalenceRules.ListCount, cancellationToken));
    }

    private static IResult? ApplyGroup(SaveEquivalenceGroupRequest request, EquivalenceGroup group)
    {
        var name = DefinitionRules.Text(request.Name, EquivalenceRules.GroupNameLength);
        if (name is null)
        {
            return ApiProblems.Validation("name", $"Ad gerekli ve en fazla {EquivalenceRules.GroupNameLength} karakter olabilir.");
        }

        var note = EquivalenceTableEndpoints.Note(request.Note, out var noteProblem);
        if (noteProblem is not null)
        {
            return noteProblem;
        }

        group.Name = name;
        group.Note = note;
        return null;
    }

    private static async Task<List<EquivalenceOverrideSummary>> OverrideSummariesAsync(
        IReadOnlyList<EquivalenceOverride> pairs, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var ids = pairs.SelectMany(p => new[] { p.ProductAId, p.ProductBId }).Distinct().ToList();
        var products = (await EquivalentRows.QueryAsync(db.Products.Where(p => ids.Contains(p.Id)), null, int.MaxValue, cancellationToken)).ToDictionary(p => p.Id);
        return [.. pairs.Select(p => new EquivalenceOverrideSummary(p.Id, products[p.ProductAId], products[p.ProductBId], p.Kind, p.Note))];
    }

    private static async Task<List<EquivalenceGroupSummary>> GroupSummariesAsync(
        IReadOnlyList<EquivalenceGroup> groups, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var ids = groups.Select(g => g.Id).ToList();
        var counts = await db.Products.AsNoTracking().Where(p => p.EquivalenceGroupId != null && ids.Contains(p.EquivalenceGroupId.Value))
            .GroupBy(p => p.EquivalenceGroupId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return [.. groups.Select(g => new EquivalenceGroupSummary(g.Id, g.Name, g.Note, counts.GetValueOrDefault(g.Id), g.RowVersion))];
    }
}
