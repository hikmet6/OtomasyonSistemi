using System.Data.SqlTypes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>Field limits and rules of a belt profile.</summary>
internal static partial class BeltProfileRules
{
    /// <summary>The column length of the code as written; the canonical code is at most <see cref="CanonicalLength"/>.</summary>
    public const int CodeLength = 20;
    public const int CanonicalLength = 10;
    public const int NoteLength = 200;

    /// <summary>The largest width or height that fits the column (precision 6, scale 2).</summary>
    public const decimal MaxDimension = 9_999.99m;

    /// <summary>The largest offset magnitude accepted; the column (precision 7, scale 2) holds more.</summary>
    public const decimal MaxOffset = 9_999.99m;

    /// <summary>Words the parser reads as something else: the length types and the HTD prefix.</summary>
    public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.Ordinal) { "LI", "LW", "LD", "LP", "LA", "HTD" };

    [GeneratedRegex(@"^(?=.*[A-Z])[A-Z0-9]+$", RegexOptions.CultureInvariant)]
    public static partial Regex CanonicalFormat();

    public static bool IsVBelt(BeltKind kind) => kind is BeltKind.Classic or BeltKind.Narrow;
}

/// <summary>The belt profile table (Kayış Profilleri) with its equivalent pairs and the standard-profile loader.</summary>
internal static class BeltProfileEndpoints
{
    private static readonly ApiProblems.UniqueIndex DuplicateCode =
        new("IX_BeltProfiles_CompanyId_CanonicalCode", "code", "Bu kodla bir kayış profili zaten var.");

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
    private static async Task<IResult> ListAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        var profiles = await db.BeltProfiles.AsNoTracking().OrderBy(p => p.Kind).ThenBy(p => p.CanonicalCode).ToListAsync(cancellationToken);
        return Results.Ok(await SummariesAsync(profiles, db, cancellationToken));
    }

    private static async Task<IResult> GetAsync(Guid id, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var profile = await db.BeltProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        return profile is null ? Results.NotFound() : Results.Ok((await SummariesAsync([profile], db, cancellationToken))[0]);
    }

    private static async Task<IResult> CreateAsync(
        SaveBeltProfileRequest request, CatalogDbContext db, ICompanyDirectory company, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var profile = new BeltProfile { Id = Guid.CreateVersion7() };
        if (await ApplyAsync(request, profile, isUsed: false, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        profile.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.BeltProfiles.Add(profile);
        return await versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateCode), await versions.BeltScopeAsync(cancellationToken), cancellationToken)
            ?? Results.Created($"/api/belt-profiles/{profile.Id}", (await SummariesAsync([profile], db, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveBeltProfileRequest request, CatalogDbContext db, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var profile = await db.BeltProfiles.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (profile is null)
        {
            return Results.NotFound();
        }

        var isUsed = await db.BeltSpecs.AnyAsync(s => s.ProfileId == id, cancellationToken);
        if (await ApplyAsync(request, profile, isUsed, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        // Even when only a pair changed, the profile itself counts as changed (who, when and its version).
        db.Entry(profile).State = EntityState.Modified;
        if (request.RowVersion is { } version)
        {
            db.Entry(profile).Property(p => p.RowVersion).OriginalValue = version;
        }

        try
        {
            return await versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateCode), await versions.BeltScopeAsync(cancellationToken), cancellationToken)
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
        catch (DbUpdateException exception) when (ApiProblems.IsForeignKeyViolation(exception, "FK_BeltSpecs_BeltProfiles_ProfileId")
            || ApiProblems.IsForeignKeyViolation(exception, "FK_BeltProfileEquivalences_BeltProfiles_"))
        {
            return ApiProblems.Conflict(UsedMeanwhileMessage);
        }
    }

    /// <summary>
    /// Adds the standard profiles that are missing (by canonical code), with standard widths and heights and no
    /// Li/Lw/La offsets (the owner enters those), and the standard equivalent pairs whose two profiles exist.
    /// </summary>
    private static async Task<IResult> LoadDefaultsAsync(
        CatalogDbContext db, ICompanyDirectory company, EquivalenceVersions versions, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var existing = await db.BeltProfiles.ToDictionaryAsync(p => p.CanonicalCode, StringComparer.Ordinal, cancellationToken);
        var added = new List<string>();
        foreach (var standard in StandardBeltProfiles.All.Where(s => !existing.ContainsKey(s.Code)))
        {
            var profile = new BeltProfile
            {
                Id = Guid.CreateVersion7(),
                CompanyId = companyId,
                Code = standard.Code,
                CanonicalCode = standard.Code,
                Kind = standard.Kind,
                Structure = standard.Structure,
                TopWidthMm = standard.TopWidthMm,
                HeightMm = standard.HeightMm,
                DefaultLengthType = standard.DefaultLengthType,
            };
            db.BeltProfiles.Add(profile);
            existing.Add(profile.CanonicalCode, profile);
            added.Add(profile.CanonicalCode);
        }

        var pairs = await db.BeltProfileEquivalences.ToListAsync(cancellationToken);
        var paired = false;
        foreach (var (first, second) in StandardBeltProfiles.Pairs)
        {
            if (existing.TryGetValue(first, out var a) && existing.TryGetValue(second, out var b))
            {
                var (low, high) = Ordered(a.Id, b.Id);
                if (!pairs.Any(p => p.ProfileAId == low && p.ProfileBId == high))
                {
                    db.BeltProfileEquivalences.Add(new BeltProfileEquivalence { ProfileAId = low, ProfileBId = high });
                    paired = true;
                }
            }
        }

        var save = () => ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateCode);
        if (added.Count > 0)
        {
            return await versions.SaveAndRaiseAsync(save, await versions.BeltScopeAsync(cancellationToken), cancellationToken)
                ?? Results.Ok(new LoadDefaultBeltProfilesResult(added));
        }

        if (await save() is { } problem)
        {
            return problem;
        }

        // Only pairs added: no profile changed, but the index reads the pairs with the definitions.
        if (paired)
        {
            await feed.DefinitionsChangedAsync();
        }

        return Results.Ok(new LoadDefaultBeltProfilesResult(added));
    }

    /// <summary>Checks the request and, when it is fine, copies it onto the profile and replaces its pairs; otherwise returns the 400.</summary>
    private static async Task<IResult?> ApplyAsync(
        SaveBeltProfileRequest request, BeltProfile profile, bool isUsed, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var code = DefinitionRules.Text(request.Code, BeltProfileRules.CodeLength);
        var canonical = CodeNormalizer.Normalize(code);
        if (code is null || canonical.Length > BeltProfileRules.CanonicalLength || !BeltProfileRules.CanonicalFormat().IsMatch(canonical))
        {
            return ApiProblems.Validation(
                "code", $"Profil kodu gerekli; en fazla {BeltProfileRules.CanonicalLength} harf ve rakamdan oluşmalı ve en az bir harf içermeli.");
        }

        if (BeltProfileRules.Reserved.Contains(canonical))
        {
            return ApiProblems.Validation("code", "Profil kodu bir uzunluk tipi (Li, Lw, Ld, Lp, La) ya da HTD olamaz.");
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return ApiProblems.Validation("kind", "Tür Klasik, Dar, Triger ya da Poly-V olmalı.");
        }

        var isVBelt = BeltProfileRules.IsVBelt(request.Kind);
        if (request.Structure is { } structure ? !Enum.IsDefined(structure) : isVBelt)
        {
            return ApiProblems.Validation("structure", "V kayış profilinde yapı Düz ya da Dişli olmalı.");
        }

        if (request.TopWidthMm is { } width && width is <= 0 or > BeltProfileRules.MaxDimension)
        {
            return ApiProblems.Validation("topWidthMm", $"Üst genişlik sıfırdan büyük ve en fazla {BeltProfileRules.MaxDimension} mm olmalı.");
        }

        if (request.HeightMm is { } height && height is <= 0 or > BeltProfileRules.MaxDimension)
        {
            return ApiProblems.Validation("heightMm", $"Yükseklik sıfırdan büyük ve en fazla {BeltProfileRules.MaxDimension} mm olmalı.");
        }

        if ((isVBelt && request.DefaultLengthType is null) || (request.DefaultLengthType is { } given && !Enum.IsDefined(given)))
        {
            return ApiProblems.Validation("defaultLengthType", "V kayış profilinde varsayılan uzunluk tipi Li, Lw ya da La olmalı.");
        }

        if (!isVBelt && request.DefaultLengthType is not null)
        {
            return ApiProblems.Validation("defaultLengthType", "Triger ve poly-V profillerinde uzunluk tipi yoktur; uzunluk çevrilmez.");
        }

        foreach (var (field, offset) in new[] { ("effectiveOffsetMm", request.EffectiveOffsetMm), ("outerOffsetMm", request.OuterOffsetMm) })
        {
            if (offset is null)
            {
                continue;
            }

            if (!isVBelt)
            {
                return ApiProblems.Validation(field, "Triger ve poly-V profillerinde Li/Lw/La farkı girilmez.");
            }

            if (Math.Abs(offset.Value) > BeltProfileRules.MaxOffset)
            {
                return ApiProblems.Validation(field, $"Uzunluk farkı en fazla {BeltProfileRules.MaxOffset} mm olabilir.");
            }
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > BeltProfileRules.NoteLength)
        {
            return ApiProblems.Validation("note", $"Açıklama en fazla {BeltProfileRules.NoteLength} karakter olabilir.");
        }

        if (isUsed && Locked(request, canonical, profile) is { } locked)
        {
            return ApiProblems.Validation(locked.Field, $"Ana kodda kullanılan profilin {locked.Name} değiştirilemez; kanonik kodlar ve referans uzunluklar bozulur.");
        }

        var equivalents = (request.EquivalentProfileIds ?? []).Distinct().ToList();
        if (equivalents.Contains(profile.Id))
        {
            return ApiProblems.Validation("equivalentProfileIds", "Bir profil kendisinin eşi olamaz.");
        }

        if (await db.BeltProfiles.CountAsync(p => equivalents.Contains(p.Id), cancellationToken) != equivalents.Count)
        {
            return ApiProblems.Validation("equivalentProfileIds", "Eş profillerden biri bulunamadı.");
        }

        profile.Code = code;
        profile.CanonicalCode = canonical;
        profile.Kind = request.Kind;
        profile.Structure = request.Structure;
        profile.TopWidthMm = request.TopWidthMm;
        profile.HeightMm = request.HeightMm;
        profile.DefaultLengthType = request.DefaultLengthType;
        profile.EffectiveOffsetMm = request.EffectiveOffsetMm;
        profile.OuterOffsetMm = request.OuterOffsetMm;
        profile.IsActive = request.IsActive;
        profile.Note = note;

        var pairs = await db.BeltProfileEquivalences.Where(e => e.ProfileAId == profile.Id || e.ProfileBId == profile.Id).ToListAsync(cancellationToken);
        db.BeltProfileEquivalences.RemoveRange(pairs.Where(p => !equivalents.Contains(Other(p, profile.Id))));
        foreach (var other in equivalents.Where(o => pairs.All(p => Other(p, profile.Id) != o)))
        {
            var (low, high) = Ordered(profile.Id, other);
            db.BeltProfileEquivalences.Add(new BeltProfileEquivalence { ProfileAId = low, ProfileBId = high });
        }

        return null;
    }

    /// <summary>
    /// The first field a used profile may not change that the request changes, or null. A missing offset may be
    /// filled in (no reference length was read with it); an entered one may not be changed or cleared.
    /// </summary>
    private static (string Field, string Name)? Locked(SaveBeltProfileRequest request, string canonical, BeltProfile profile) =>
        canonical != profile.CanonicalCode ? ("code", "kodu")
        : request.Kind != profile.Kind ? ("kind", "türü")
        : request.DefaultLengthType != profile.DefaultLengthType ? ("defaultLengthType", "varsayılan uzunluk tipi")
        : profile.EffectiveOffsetMm is not null && request.EffectiveOffsetMm != profile.EffectiveOffsetMm ? ("effectiveOffsetMm", "Lw−Li farkı")
        : profile.OuterOffsetMm is not null && request.OuterOffsetMm != profile.OuterOffsetMm ? ("outerOffsetMm", "La−Li farkı")
        : null;

    private static Guid Other(BeltProfileEquivalence pair, Guid id) => pair.ProfileAId == id ? pair.ProfileBId : pair.ProfileAId;

    /// <summary>The pair in the order the check constraint wants: SQL Server's uniqueidentifier order, not <see cref="Guid.CompareTo(Guid)"/>.</summary>
    private static (Guid Low, Guid High) Ordered(Guid x, Guid y) => new SqlGuid(x).CompareTo(new SqlGuid(y)) < 0 ? (x, y) : (y, x);

    private static async Task<List<BeltProfileSummary>> SummariesAsync(IReadOnlyList<BeltProfile> profiles, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var ids = profiles.Select(p => p.Id).ToList();
        var pairs = await db.BeltProfileEquivalences.AsNoTracking()
            .Where(e => ids.Contains(e.ProfileAId) || ids.Contains(e.ProfileBId)).ToListAsync(cancellationToken);
        var used = await db.BeltSpecs.AsNoTracking().Where(s => ids.Contains(s.ProfileId)).Select(s => s.ProfileId).Distinct().ToListAsync(cancellationToken);
        return [.. profiles.Select(p => new BeltProfileSummary(
            p.Id, p.Code, p.CanonicalCode, p.Kind, p.Structure, p.TopWidthMm, p.HeightMm, p.DefaultLengthType, p.EffectiveOffsetMm,
            p.OuterOffsetMm, p.IsActive, p.Note,
            [.. pairs.Where(e => e.ProfileAId == p.Id || e.ProfileBId == p.Id).Select(e => Other(e, p.Id)).Order()],
            used.Contains(p.Id), p.RowVersion))];
    }
}

/// <summary>
/// The standard profiles the owner chose (2026-12-03) with their ISO top widths and heights. Timing and poly-V
/// profiles carry no dimensions: their width is that of the belt, not the profile. No Li/Lw/La offset is written here.
/// </summary>
internal static class StandardBeltProfiles
{
    public sealed record Standard(string Code, BeltKind Kind, BeltStructure? Structure, decimal? TopWidthMm, decimal? HeightMm, BeltLengthType? DefaultLengthType);

    public static readonly IReadOnlyList<Standard> All =
    [
        Classic("A", BeltStructure.Plain, 13, 8),
        Classic("B", BeltStructure.Plain, 17, 11),
        Classic("C", BeltStructure.Plain, 22, 14),
        Classic("Z", BeltStructure.Plain, 10, 6),
        Narrow("SPZ", BeltStructure.Plain, 9.7m, 8),
        Narrow("SPA", BeltStructure.Plain, 12.7m, 10),
        Narrow("SPB", BeltStructure.Plain, 16.3m, 13),
        Narrow("SPC", BeltStructure.Plain, 22, 18),
        Narrow("XPZ", BeltStructure.Cogged, 9.7m, 8),
        Narrow("XPA", BeltStructure.Cogged, 12.7m, 10),
        Narrow("XPB", BeltStructure.Cogged, 16.3m, 13),
        Narrow("XPC", BeltStructure.Cogged, 22, 18),
        Classic("AX", BeltStructure.Cogged, 13, 8),
        Classic("BX", BeltStructure.Cogged, 17, 11),
        Classic("CX", BeltStructure.Cogged, 22, 14),
        Other("3M", BeltKind.Timing),
        Other("5M", BeltKind.Timing),
        Other("8M", BeltKind.Timing),
        Other("14M", BeltKind.Timing),
        Other("T5", BeltKind.Timing),
        Other("T10", BeltKind.Timing),
        Other("AT5", BeltKind.Timing),
        Other("AT10", BeltKind.Timing),
        Other("GT2", BeltKind.Timing),
        Other("PJ", BeltKind.PolyV),
        Other("PK", BeltKind.PolyV),
        Other("PL", BeltKind.PolyV),
    ];

    /// <summary>The conditionally equivalent pairs the owner named: a cogged profile can stand in for the plain one of the same size.</summary>
    public static readonly IReadOnlyList<(string, string)> Pairs = [("B", "BX"), ("SPB", "XPB")];

    private static Standard Classic(string code, BeltStructure structure, decimal width, decimal height) =>
        new(code, BeltKind.Classic, structure, width, height, BeltLengthType.Li);

    private static Standard Narrow(string code, BeltStructure structure, decimal width, decimal height) =>
        new(code, BeltKind.Narrow, structure, width, height, BeltLengthType.Lw);

    private static Standard Other(string code, BeltKind kind) => new(code, kind, null, null, null, null);
}
