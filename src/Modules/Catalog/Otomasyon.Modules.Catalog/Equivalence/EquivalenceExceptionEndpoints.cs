using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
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

    private const string StaleOverrideMessage = "İstisna siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const string StaleMembersMessage = "Grubun kartları siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const string TakenMeanwhileMessage = "Kartlardan biri siz kaydederken başka bir gruba alındı; yeniden deneyin.";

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

    private static async Task<IResult> OverridesAsync(Guid? productId, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await OverrideRowsAsync(productId, db, EquivalenceRules.ListCount, cancellationToken));

    internal static async Task<List<EquivalenceOverrideSummary>> OverrideRowsAsync(Guid? productId, CatalogDbContext db, int limit, CancellationToken cancellationToken)
    {
        var rows = db.EquivalenceOverrides.AsNoTracking();
        if (productId is { } id)
        {
            rows = rows.Where(o => o.ProductAId == id || o.ProductBId == id);
        }

        var list = await rows.OrderByDescending(o => o.CreatedAt).Take(limit).ToListAsync(cancellationToken);
        return await OverrideSummariesAsync(list, db, cancellationToken);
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

        if (RowVersions.IsStale(request.RowVersion, pair.RowVersion))
        {
            return ApiProblems.Conflict(StaleOverrideMessage);
        }

        if (await ApplyOverrideAsync(request, pair, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        try
        {
            if (await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateOverride) is { } saveProblem)
            {
                return saveProblem;
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleOverrideMessage);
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
        var ids = new[] { request.ProductAId, request.ProductBId };
        var found = (await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();
        return EquivalenceExceptionRules.ApplyOverride(request, pair, found) is { } problem ? ApiProblems.Validation(problem.Field, problem.Message) : null;
    }

    private static async Task<IResult> GroupsAsync(string? q, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await GroupRowsAsync(q, db, EquivalenceRules.ListCount, cancellationToken));

    internal static async Task<List<EquivalenceGroupSummary>> GroupRowsAsync(string? q, CatalogDbContext db, int limit, CancellationToken cancellationToken)
    {
        var rows = db.EquivalenceGroups.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var key = SearchText.Fold(q, EquivalenceRules.GroupNameLength);
            rows = rows.Where(g => g.NameSearchKey.Contains(key));
        }

        var list = await rows.OrderBy(g => g.Name).Take(limit).ToListAsync(cancellationToken);
        return await GroupSummariesAsync(list, db, cancellationToken);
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
        await HoldGroupAsync(id, db, cancellationToken);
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
    /// Holds a group to the end of the transaction, before any of its cards (the Excel import too, so nobody waits crosswise): of two changes of the members the second sees what
    /// the first left, and a deletion waits for them. False when there is no such group.
    /// </summary>
    internal static async Task<bool> HoldGroupAsync(Guid id, CatalogDbContext db, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Guid>($"SELECT [Id] AS [Value] FROM [catalog].[EquivalenceGroups] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {id}")
            .ToListAsync(cancellationToken)).Count > 0;

    /// <summary>
    /// Replaces the members. Only cards of a category kept by hand (Elle, on the card's category or above it) may join:
    /// the other cards are matched by their key. A card in another group must leave it there first. The save says which
    /// members its window read; the group's row says nothing of them, so they are compared with the ones stored now.
    /// </summary>
    private static async Task<IResult> SetMembersAsync(
        Guid id, SetEquivalenceGroupMembersRequest request, CatalogDbContext db, EquivalenceSnapshots snapshots, ICatalogChangeFeed feed,
        CancellationToken cancellationToken)
    {
        var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await HoldGroupAsync(id, db, cancellationToken))
        {
            return Results.NotFound();
        }

        var stored = await db.Products.Where(p => p.EquivalenceGroupId == id).Select(p => p.Id).ToListAsync(cancellationToken);
        if (request.Opened is { } opened && !stored.ToHashSet().SetEquals(opened))
        {
            return ApiProblems.Conflict(StaleMembersMessage);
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

        if (cards.FirstOrDefault(c => !EquivalenceExceptionRules.MayJoin(dictionary, c.CategoryId)) is { } automatic)
        {
            return ApiProblems.Validation("productIds", EquivalenceExceptionRules.Automatic(automatic.InternalCode));
        }

        if (cards.FirstOrDefault(c => c.EquivalenceGroupId is { } other && other != id) is { } elsewhere)
        {
            var other = await db.EquivalenceGroups.AsNoTracking().Where(g => g.Id == elsewhere.EquivalenceGroupId).Select(g => g.Name).SingleAsync(cancellationToken);
            return ApiProblems.Validation("productIds", EquivalenceExceptionRules.Elsewhere(elsewhere.InternalCode, other));
        }

        // Only the members seen above leave: one an import adds at this moment stays. A card another group took meanwhile is not taken from it.
        var leaving = stored.Except(ids).ToList();
        await db.Products.Where(p => p.EquivalenceGroupId == id && leaving.Contains(p.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.EquivalenceGroupId, (Guid?)null), cancellationToken);
        var joined = await db.Products.Where(p => ids.Contains(p.Id) && (p.EquivalenceGroupId == null || p.EquivalenceGroupId == id))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.EquivalenceGroupId, id), cancellationToken);
        if (joined != ids.Count)
        {
            return ApiProblems.Conflict(TakenMeanwhileMessage);
        }

        await transaction.CommitAsync(cancellationToken);
        await feed.DefinitionsChangedAsync();
        return Results.Ok(await EquivalentRows.QueryAsync(db.Products.Where(p => p.EquivalenceGroupId == id), null, EquivalenceRules.ListCount, cancellationToken));
    }

    private static IResult? ApplyGroup(SaveEquivalenceGroupRequest request, EquivalenceGroup group) =>
        EquivalenceExceptionRules.ApplyGroup(request, group) is { } problem ? ApiProblems.Validation(problem.Field, problem.Message) : null;

    private static async Task<List<EquivalenceOverrideSummary>> OverrideSummariesAsync(
        IReadOnlyList<EquivalenceOverride> pairs, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var ids = pairs.SelectMany(p => new[] { p.ProductAId, p.ProductBId }).Distinct().ToList();
        var products = (await EquivalentRows.QueryAsync(db.Products.Where(p => ids.Contains(p.Id)), null, int.MaxValue, cancellationToken)).ToDictionary(p => p.Id);
        return [.. pairs.Select(p => new EquivalenceOverrideSummary(p.Id, products[p.ProductAId], products[p.ProductBId], p.Kind, p.Note, p.RowVersion))];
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
