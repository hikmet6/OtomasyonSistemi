using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>A refused belt profile: the request field and the Turkish reason.</summary>
internal sealed record BeltProfileProblem(string Field, string Message);

/// <summary>
/// The one place a belt profile is checked and written (issue 13 took it out of the endpoint so the Excel template and the
/// screen share it): code rules, kind, structure, dimensions, length type and offsets, and the lock on a profile some base
/// code uses (its code, kind, length type and entered offsets stay). Saving and raising the equivalence version is the
/// caller's (<see cref="Equivalence.EquivalenceVersions.SaveAndRaiseAsync{TError}"/>).
/// </summary>
internal sealed class BeltProfileWriter(CatalogDbContext db)
{
    /// <summary>
    /// Checks the request and, unless <paramref name="checkOnly"/>, copies it onto the tracked <paramref name="profile"/> and
    /// replaces its pairs. <paramref name="pendingIds"/> are profiles added in the same save (an import's new rows), which
    /// may be named as equivalents before they exist.
    /// </summary>
    public async Task<BeltProfileProblem?> ApplyAsync(
        SaveBeltProfileRequest request, BeltProfile profile, bool isUsed, CancellationToken cancellationToken,
        IReadOnlySet<Guid>? pendingIds = null, bool checkOnly = false)
    {
        var code = DefinitionRules.Text(request.Code, BeltProfileRules.CodeLength);
        var canonical = CodeNormalizer.Normalize(code);
        if (code is null || canonical.Length > BeltProfileRules.CanonicalLength || !BeltProfileRules.CanonicalFormat().IsMatch(canonical))
        {
            return new("code", $"Profil kodu gerekli; en fazla {BeltProfileRules.CanonicalLength} harf ve rakamdan oluşmalı ve en az bir harf içermeli.");
        }

        if (BeltProfileRules.Reserved.Contains(canonical))
        {
            return new("code", "Profil kodu bir uzunluk tipi (Li, Lw, Ld, Lp, La) ya da HTD olamaz.");
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return new("kind", "Tür Klasik, Dar, Triger ya da Poly-V olmalı.");
        }

        var isVBelt = BeltProfileRules.IsVBelt(request.Kind);
        if (request.Structure is { } structure ? !Enum.IsDefined(structure) : isVBelt)
        {
            return new("structure", "V kayış profilinde yapı Düz ya da Dişli olmalı.");
        }

        if (request.TopWidthMm is { } width && width is <= 0 or > BeltProfileRules.MaxDimension)
        {
            return new("topWidthMm", $"Üst genişlik sıfırdan büyük ve en fazla {BeltProfileRules.MaxDimension} mm olmalı.");
        }

        if (request.HeightMm is { } height && height is <= 0 or > BeltProfileRules.MaxDimension)
        {
            return new("heightMm", $"Yükseklik sıfırdan büyük ve en fazla {BeltProfileRules.MaxDimension} mm olmalı.");
        }

        if ((isVBelt && request.DefaultLengthType is null) || (request.DefaultLengthType is { } given && !Enum.IsDefined(given)))
        {
            return new("defaultLengthType", "V kayış profilinde varsayılan uzunluk tipi Li, Lw ya da La olmalı.");
        }

        if (!isVBelt && request.DefaultLengthType is not null)
        {
            return new("defaultLengthType", "Triger ve poly-V profillerinde uzunluk tipi yoktur; uzunluk çevrilmez.");
        }

        foreach (var (field, offset) in new[] { ("effectiveOffsetMm", request.EffectiveOffsetMm), ("outerOffsetMm", request.OuterOffsetMm) })
        {
            if (offset is null)
            {
                continue;
            }

            if (!isVBelt)
            {
                return new(field, "Triger ve poly-V profillerinde Li/Lw/La farkı girilmez.");
            }

            if (Math.Abs(offset.Value) > BeltProfileRules.MaxOffset)
            {
                return new(field, $"Uzunluk farkı en fazla {BeltProfileRules.MaxOffset} mm olabilir.");
            }
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > BeltProfileRules.NoteLength)
        {
            return new("note", $"Açıklama en fazla {BeltProfileRules.NoteLength} karakter olabilir.");
        }

        if (isUsed && Locked(request, canonical, profile) is { } locked)
        {
            return new(locked.Field, $"Ana kodda kullanılan profilin {locked.Name} değiştirilemez; kanonik kodlar ve referans uzunluklar bozulur.");
        }

        var equivalents = (request.EquivalentProfileIds ?? []).Distinct().ToList();
        if (equivalents.Contains(profile.Id))
        {
            return new("equivalentProfileIds", "Bir profil kendisinin eşi olamaz.");
        }

        var stored = equivalents.Where(id => pendingIds?.Contains(id) != true).ToList();
        if (await db.BeltProfiles.CountAsync(p => stored.Contains(p.Id), cancellationToken) != stored.Count)
        {
            return new("equivalentProfileIds", "Eş profillerden biri bulunamadı.");
        }

        if (checkOnly)
        {
            return null;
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

        // The stored pairs plus those added earlier in the same save (two import rows naming each other add one pair).
        var pairs = await db.BeltProfileEquivalences.Where(e => e.ProfileAId == profile.Id || e.ProfileBId == profile.Id).ToListAsync(cancellationToken);
        pairs.AddRange(db.BeltProfileEquivalences.Local
            .Where(e => (e.ProfileAId == profile.Id || e.ProfileBId == profile.Id) && db.Entry(e).State == EntityState.Added && !pairs.Contains(e)));
        db.BeltProfileEquivalences.RemoveRange(pairs.Where(p => !equivalents.Contains(BeltProfileEndpoints.Other(p, profile.Id))));
        foreach (var other in equivalents.Where(o => pairs.All(p => BeltProfileEndpoints.Other(p, profile.Id) != o)))
        {
            var (low, high) = BeltProfileEndpoints.Ordered(profile.Id, other);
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
}
