using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory;

internal static class BinEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.BinsView);
        var manage = PermissionPolicy.For(InventoryPermissions.BinsManage);

        api.MapGet("/bins/branches", BranchesAsync).RequireAuthorization(view);
        api.MapGet("/bins/resolve", ResolveAsync).RequireAuthorization(view);
        api.MapGet("/branches/{branchId:guid}/bins", ListAsync).RequireAuthorization(view);
        api.MapPost("/branches/{branchId:guid}/bins", CreateAsync).RequireAuthorization(manage);
        api.MapPost("/branches/{branchId:guid}/bins/batch", BatchAsync).RequireAuthorization(manage);
        api.MapGet("/bins/{id:guid}", GetAsync).RequireAuthorization(view);
        api.MapPut("/bins/{id:guid}", UpdateAsync).RequireAuthorization(manage);
        api.MapDelete("/bins/{id:guid}", DeleteAsync).RequireAuthorization(manage);
    }

    /// <summary>The locations the caller may see, with their shelf counts: the Bins screen's location picker.</summary>
    private static async Task<IResult> BranchesAsync(
        IBranchDirectory branches, BinAccess access, InventoryDbContext db, CancellationToken cancellationToken)
    {
        var levels = (await access.ListAsync(cancellationToken)).ToDictionary(e => e.BranchId, e => e.Level);
        var visible = (await branches.ListAsync(cancellationToken)).Where(b => levels.ContainsKey(b.Id)).ToList();
        var ids = visible.Select(b => b.Id).ToList();
        var counts = await db.Bins.AsNoTracking()
            .Where(b => b.Kind == BinKind.Shelf && ids.Contains(b.BranchId))
            .GroupBy(b => b.BranchId)
            .Select(g => new { BranchId = g.Key, Total = g.Count(), Active = g.Count(b => b.IsActive) })
            .ToDictionaryAsync(c => c.BranchId, cancellationToken);

        return Results.Ok(visible.Select(b => new BinBranchSummary(
            b.Id,
            b.Code,
            b.Name,
            levels[b.Id] == BranchAccessLevel.Operate,
            counts.TryGetValue(b.Id, out var count) ? count.Total : 0,
            count?.Active ?? 0)).ToList());
    }

    /// <summary>
    /// The bin a label names (<c>B:&lt;location&gt;:&lt;bin&gt;</c>), for the Raf Sorgula screen (issue 08) and the scan
    /// button (16). Only the label form is read, so a bare bin code never picks one location's bin by chance. An inactive
    /// bin is returned (the screen says it is inactive).
    /// </summary>
    private static async Task<IResult> ResolveAsync(
        string? label, IBranchDirectory branches, IBinDirectory bins, BinAccess access, CancellationToken cancellationToken)
    {
        if (!BinLabel.TryParse(label, out var branchCode, out var binCode))
        {
            return ApiProblems.Validation("label", "Raf etiketi okunamadı; etiket B:LOKASYON:RAF biçiminde olmalı (ör. B:MAGAZA:AB01).");
        }

        // The location is checked before the bin, so a caller who may not see it gets 403 whether or not the bin
        // exists there: bin codes cannot be tried out at a closed location.
        var branch = (await branches.ListAsync(cancellationToken)).SingleOrDefault(b => b.Code == branchCode);
        if (branch is null)
        {
            return Results.NotFound();
        }

        if (!await access.CanViewAsync(branch.Id, cancellationToken))
        {
            return ApiProblems.Forbidden(ApiProblems.NoBranchAccess);
        }

        var bin = await bins.FindByCodeAsync(branchCode, binCode, cancellationToken);
        return bin is null ? Results.NotFound() : Results.Ok(bin);
    }

    private static async Task<IResult> ListAsync(
        Guid branchId,
        BinKind? kind,
        string? q,
        bool? isActive,
        string? prefix,
        IBranchDirectory branches,
        BinAccess access,
        InventoryDbContext db,
        BinAreaProvisioner areas,
        BinDirectory directory,
        CancellationToken cancellationToken)
    {
        var branch = await branches.FindAsync(branchId, cancellationToken);
        if (branch is null)
        {
            return Results.NotFound();
        }

        if (!await access.CanViewAsync(branchId, cancellationToken))
        {
            return ApiProblems.Forbidden(ApiProblems.NoBranchAccess);
        }

        if (!TryPrefix(prefix, out var letters))
        {
            return ApiProblems.Validation("prefix", "Raf harfi yalnızca A-Z harflerinden oluşabilir.");
        }

        // Self-repair: a location whose creation hook failed gets its areas the first time it is looked at.
        await areas.EnsureAsync(branchId, cancellationToken);

        var bins = await ListQuery(db, branchId, kind, q, isActive, letters).Take(BinRules.MaxListed).ToListAsync(cancellationToken);
        return Results.Ok(bins.Select(b => directory.ToInfo(b, branch)).ToList());
    }

    /// <summary>A location's bin list query, ordered (the screen takes the first <see cref="BinRules.MaxListed"/>; the Excel export all).</summary>
    internal static IQueryable<Bin> ListQuery(InventoryDbContext db, Guid branchId, BinKind? kind, string? q, bool? isActive, string? prefix)
    {
        var query = db.Bins.AsNoTracking().Where(b => b.BranchId == branchId);
        if (kind is { } wanted)
        {
            query = query.Where(b => b.Kind == wanted);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = CodeNormalizer.UpperTrimmed(q);
            query = query.Where(b => b.Code.Contains(text));
        }

        if (isActive is { } active)
        {
            query = query.Where(b => b.IsActive == active);
        }

        if (prefix is not null)
        {
            // The screen's "Raf harfi": the letters before the first non-letter (A matches A01 and A-01, not AB01).
            query = query.Where(b => b.Code == prefix || EF.Functions.Like(b.Code, prefix + "[^A-Z]%"));
        }

        return BinDirectory.Ordered(query);
    }

    /// <summary>The letters of "Raf harfi" in capitals, null when none are given; false for anything else than a few letters.</summary>
    internal static bool TryPrefix(string? text, out string? prefix)
    {
        prefix = string.IsNullOrWhiteSpace(text) ? null : CodeNormalizer.UpperTrimmed(text);
        return prefix is null || (prefix.Length <= 10 && prefix.All(char.IsAsciiLetter));
    }

    private static async Task<IResult> GetAsync(Guid id, IBinDirectory bins, BinAccess access, CancellationToken cancellationToken)
    {
        var bin = await bins.FindAsync(id, cancellationToken);
        if (bin is null)
        {
            return Results.NotFound();
        }

        return await access.CanViewAsync(bin.BranchId, cancellationToken) ? Results.Ok(bin) : ApiProblems.Forbidden(ApiProblems.NoBranchAccess);
    }

    private static async Task<IResult> CreateAsync(
        Guid branchId,
        CreateBinRequest request,
        IBranchDirectory branches,
        BinAccess access,
        BinWriter writer,
        BinDirectory directory,
        CancellationToken cancellationToken)
    {
        var branch = await branches.FindAsync(branchId, cancellationToken);
        if (branch is null)
        {
            return Results.NotFound();
        }

        if (!await access.CanOperateAsync(branchId, cancellationToken))
        {
            return ApiProblems.Forbidden(ApiProblems.NoBranchOperate);
        }

        var result = await writer.CreateAsync(branchId, request, cancellationToken);
        return result.Error is { } error
            ? error.ToHttp()
            : Results.Created($"/api/bins/{result.Value!.Id}", directory.ToInfo(result.Value, branch));
    }

    private static async Task<IResult> BatchAsync(
        Guid branchId,
        BinBatchRequest request,
        IBranchDirectory branches,
        BinAccess access,
        BinWriter writer,
        CancellationToken cancellationToken)
    {
        if (!await branches.ExistsAsync(branchId, cancellationToken))
        {
            return Results.NotFound();
        }

        if (!await access.CanOperateAsync(branchId, cancellationToken))
        {
            return ApiProblems.Forbidden(ApiProblems.NoBranchOperate);
        }

        var result = await writer.CreateManyAsync(branchId, request.Codes, request.Note, request.DryRun, cancellationToken);
        return result.Error is { } error ? error.ToHttp() : Results.Ok(result.Value);
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        UpdateBinRequest request,
        IBinDirectory bins,
        IBranchDirectory branches,
        BinAccess access,
        BinWriter writer,
        BinDirectory directory,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (await OperableAsync(id, bins, access, cancellationToken) is { } refused)
        {
            return refused;
        }

        var result = await writer.UpdateAsync(id, request, cancellationToken);
        LiveFilters.PublishClosedTask(http, writer.TaskClosedAt);
        if (result.Error is { } error)
        {
            return error.ToHttp();
        }

        var branch = await branches.FindAsync(result.Value!.BranchId, cancellationToken);
        return Results.Ok(directory.ToInfo(result.Value, branch!));
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, IBinDirectory bins, BinAccess access, BinWriter writer, CancellationToken cancellationToken)
    {
        if (await OperableAsync(id, bins, access, cancellationToken) is { } refused)
        {
            return refused;
        }

        return await writer.DeleteAsync(id, cancellationToken) is { } error ? error.ToHttp() : Results.NoContent();
    }

    /// <summary>404 for an unknown bin, 403 when the caller may not operate at its location, otherwise null.</summary>
    private static async Task<IResult?> OperableAsync(Guid id, IBinDirectory bins, BinAccess access, CancellationToken cancellationToken)
    {
        var bin = await bins.FindAsync(id, cancellationToken);
        if (bin is null)
        {
            return Results.NotFound();
        }

        return await access.CanOperateAsync(bin.BranchId, cancellationToken) ? null : ApiProblems.Forbidden(ApiProblems.NoBranchOperate);
    }
}
