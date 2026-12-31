using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>The belt profile table (Kayış Profilleri) with its equivalent pairs.</summary>
internal static class BeltProfileEndpoints
{
    private const string StaleMessage = "Profil siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const string UsedMeanwhileMessage = "Profil siz silerken bir ana kodda kullanıldı ya da bir eşe bağlandı; silinemez, gerekirse pasife alın.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var profiles = api.MapGroup("/belt-profiles");
        var view = PermissionPolicy.For(CatalogPermissions.ProductsView);
        profiles.MapGet("/", ListAsync).RequireAuthorization(view);
        profiles.MapGet("/{id:guid}", GetAsync).RequireAuthorization(view);

        // No reference-data filter: each save raises the dictionary version, which reloads the definitions and the reference
        // data with them; the filter made a second reload (review 08 platform N9).
        var manage = profiles.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.DefinitionsManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
        manage.MapDelete("/{id:guid}", DeleteAsync);
        manage.MapPost("/load-defaults", LoadDefaultsAsync);
    }

    /// <summary>Lists every profile, passive ones included, by kind and code.</summary>
    /// <summary>The profile list's query (the screen and the Excel export).</summary>
    internal static IQueryable<BeltProfile> ListQuery(CatalogDbContext db) => db.BeltProfiles.AsNoTracking().OrderBy(p => p.Kind).ThenBy(p => p.CanonicalCode);

    private static async Task<IResult> ListAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        var profiles = await ListQuery(db).ToListAsync(cancellationToken);
        return Results.Ok(await SummariesAsync(profiles, db, cancellationToken));
    }

    private static async Task<IResult> GetAsync(Guid id, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var profile = await db.BeltProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        return profile is null ? Results.NotFound() : Results.Ok((await SummariesAsync([profile], db, cancellationToken))[0]);
    }

    private static async Task<IResult> CreateAsync(
        SaveBeltProfileRequest request, CatalogDbContext db, BeltProfileWriter writer, ICompanyDirectory company, EquivalenceVersions versions,
        CancellationToken cancellationToken)
    {
        var profile = new BeltProfile { Id = Guid.CreateVersion7() };
        if (await writer.ApplyAsync(request, profile, isUsed: false, cancellationToken) is { } problem)
        {
            return ApiProblems.Validation(problem.Field, problem.Message);
        }

        profile.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.BeltProfiles.Add(profile);
        return await versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, BeltProfileRules.DuplicateCode), await versions.BeltScopeAsync(cancellationToken), cancellationToken)
            ?? Results.Created($"/api/belt-profiles/{profile.Id}", (await SummariesAsync([profile], db, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveBeltProfileRequest request, CatalogDbContext db, BeltProfileWriter writer, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var profile = await db.BeltProfiles.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (profile is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, profile.RowVersion))
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: StaleMessage);
        }

        var isUsed = await db.BeltSpecs.AnyAsync(s => s.ProfileId == id, cancellationToken);
        if (await writer.ApplyAsync(request, profile, isUsed, cancellationToken) is { } problem)
        {
            return ApiProblems.Validation(problem.Field, problem.Message);
        }

        // Even when only a pair changed, the profile itself counts as changed (who, when and its version).
        db.Entry(profile).State = EntityState.Modified;

        try
        {
            return await versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, BeltProfileRules.DuplicateCode), await versions.BeltScopeAsync(cancellationToken), cancellationToken)
                ?? Results.Ok((await SummariesAsync([profile], db, cancellationToken))[0]);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: StaleMessage);
        }
    }

    /// <summary>Deletes a profile no base code uses, with its pairs; a used profile is made passive instead.</summary>
    private static async Task<IResult> DeleteAsync(Guid id, CatalogDbContext db, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var profile = await db.BeltProfiles.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (profile is null)
        {
            return Results.NotFound();
        }

        if (await db.BeltSpecs.AnyAsync(s => s.ProfileId == id, cancellationToken))
        {
            return ApiProblems.Validation("id", "Ana kodda kullanılan profil silinemez; pasife alın.");
        }

        db.BeltProfileEquivalences.RemoveRange(
            await db.BeltProfileEquivalences.Where(e => e.ProfileAId == id || e.ProfileBId == id).ToListAsync(cancellationToken));
        db.BeltProfiles.Remove(profile);
        return await versions.SaveAndRaiseAsync(() => DeleteSaveAsync(db, cancellationToken), await versions.BeltScopeAsync(cancellationToken), cancellationToken)
            ?? Results.NoContent();
    }

    private static async Task<IResult?> DeleteSaveAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception, "FK_BeltSpecs_BeltProfiles_ProfileId")
            || SqlErrors.IsForeignKeyViolation(exception, "FK_BeltProfileEquivalences_BeltProfiles_"))
        {
            return ApiProblems.Conflict(UsedMeanwhileMessage);
        }
    }

    private static async Task<IResult> LoadDefaultsAsync(BeltProfileDefaultsLoader loader, CancellationToken cancellationToken) =>
        (await loader.LoadAsync(cancellationToken)).ToHttp(Results.Ok);

    private static async Task<List<BeltProfileSummary>> SummariesAsync(IReadOnlyList<BeltProfile> profiles, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var ids = profiles.Select(p => p.Id).ToList();
        var pairs = await db.BeltProfileEquivalences.AsNoTracking()
            .Where(e => ids.Contains(e.ProfileAId) || ids.Contains(e.ProfileBId)).ToListAsync(cancellationToken);
        var used = await db.BeltSpecs.AsNoTracking().Where(s => ids.Contains(s.ProfileId)).Select(s => s.ProfileId).Distinct().ToListAsync(cancellationToken);
        return [.. profiles.Select(p => new BeltProfileSummary(
            p.Id, p.Code, p.CanonicalCode, p.Kind, p.Structure, p.TopWidthMm, p.HeightMm, p.DefaultLengthType, p.EffectiveOffsetMm,
            p.OuterOffsetMm, p.IsActive, p.Note,
            [.. pairs.Where(e => e.ProfileAId == p.Id || e.ProfileBId == p.Id).Select(e => BeltProfileRules.Other(e, p.Id)).Order()],
            used.Contains(p.Id), p.RowVersion))];
    }
}
