using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory;

internal static class BinEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.BinsView);
        var manage = PermissionPolicy.For(InventoryPermissions.BinsManage);

        api.MapGet("/branches/{branchId:guid}/bins", ListAsync).RequireAuthorization(view);
        api.MapPost("/branches/{branchId:guid}/bins", CreateAsync).RequireAuthorization(manage);
        api.MapPost("/branches/{branchId:guid}/bins/batch", BatchAsync).RequireAuthorization(manage);
        api.MapGet("/bins/{id:guid}", GetAsync).RequireAuthorization(view);
        api.MapPut("/bins/{id:guid}", UpdateAsync).RequireAuthorization(manage);
        api.MapDelete("/bins/{id:guid}", DeleteAsync).RequireAuthorization(manage);
    }

    private static async Task<IResult> ListAsync(
        Guid branchId,
        BinKind? kind,
        string? q,
        bool? isActive,
        IBranchDirectory branches,
        BinAccess access,
        InventoryDbContext db,
        BinAreaProvisioner areas,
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

        // Self-repair: a location whose creation hook failed gets its areas the first time it is looked at.
        await areas.EnsureAsync(branchId, cancellationToken);

        var query = db.Bins.AsNoTracking().Where(b => b.BranchId == branchId);
        if (kind is { } wanted)
        {
            query = query.Where(b => b.Kind == wanted);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim().ToUpperInvariant();
            query = query.Where(b => b.Code.Contains(text));
        }

        if (isActive is { } active)
        {
            query = query.Where(b => b.IsActive == active);
        }

        var bins = await BinDirectory.Ordered(query).Take(BinRules.MaxListed).ToListAsync(cancellationToken);
        return Results.Ok(bins.Select(b => BinDirectory.ToInfo(b, branch)).ToList());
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
            : Results.Created($"/api/bins/{result.Value!.Id}", BinDirectory.ToInfo(result.Value, branch));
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
        CancellationToken cancellationToken)
    {
        if (await OperableAsync(id, bins, access, cancellationToken) is { } refused)
        {
            return refused;
        }

        var result = await writer.UpdateAsync(id, request, cancellationToken);
        if (result.Error is { } error)
        {
            return error.ToHttp();
        }

        var branch = await branches.FindAsync(result.Value!.BranchId, cancellationToken);
        return Results.Ok(BinDirectory.ToInfo(result.Value, branch!));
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
