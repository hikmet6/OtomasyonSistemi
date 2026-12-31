using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Writing;

/// <summary>
/// Writes base codes (Ana Kod): the one place the base-code rules live. The canonical code comes from the category's
/// code scheme: a standard code is normalized (<see cref="CodeNormalizer"/>); a belt code is parsed
/// (<see cref="BeltCodeParser"/>) and its canonical code and dimensions come from the parse.
/// </summary>
internal sealed class BaseCodeWriter(CatalogDbContext db, BeltProfileSource profiles, ICompanyDirectory company)
{
    private static readonly ApiProblems.UniqueIndex DuplicateCode =
        new("IX_BaseCodes_CompanyId_CategoryId_CanonicalCode", "code", "Bu kategoride bu ana kod zaten var.");

    private const string ProfileForeignKey = "FK_BeltSpecs_BeltProfiles_ProfileId";

    private const string ProfileGoneMessage = "Kayış profili siz kaydederken başka biri tarafından silindi; profili yeniden seçip kaydedin.";

    private const string StaleMessage = "Ana kod siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const string ChangedMeanwhileMessage = "Ana kodlardan biri yazılırken başka biri tarafından değiştirildi; yeniden deneyin.";

    public const string SizeQueryMessage = "Bu bir ölçü sorgusu (üst genişlik × uzunluk), ana kod değil; profil ve uzunluk yazın (ör. B 1350 Li).";

    public static string InchMessage(InchDesignation inch) =>
        $"\"{inch.Text}\" bir inç gösterimi, ana kod olamaz; bunu metrik kartın Alternatif Kod (İnç gösterimi) olarak girin.";

    public static string PassiveMessage(BeltProfileInfo profile) => $"{profile.Code} profili pasif; yeni ana kodda kullanılamaz.";

    /// <summary>The canonical code, the belt read from the code (belt scheme only), or the Turkish reason the code is refused.</summary>
    public sealed record Resolution(string? CanonicalCode, ParsedBeltCode? Belt, string? Problem);

    public async Task<WriteResult<BaseCode>> CreateAsync(SaveBaseCodeRequest request, CancellationToken cancellationToken)
    {
        var added = await AddAsync(request, cancellationToken);
        return added.Value is { } baseCode ? await SaveAsync(baseCode, cancellationToken) : added;
    }

    /// <summary>Checks a new base code and adds it to the context without saving: the card writer saves it with the card that needs it.</summary>
    public async Task<WriteResult<BaseCode>> AddAsync(SaveBaseCodeRequest request, CancellationToken cancellationToken)
    {
        var baseCode = new BaseCode { Id = Guid.CreateVersion7() };
        if (await ApplyAsync(request, baseCode, cancellationToken) is { } problem)
        {
            return problem;
        }

        baseCode.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.BaseCodes.Add(baseCode);
        return baseCode;
    }

    /// <summary>
    /// Checks a change of a tracked base code (with its values and belt) and applies it without saving (issue 13: an import saves a
    /// part at once). An import is last-writer-wins, but the windows holding the base code see a new version.
    /// </summary>
    public Task<WriteError?> ChangeAsync(BaseCode tracked, SaveBaseCodeRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(request, tracked, cancellationToken);

    /// <summary>Saves what <see cref="AddAsync"/> and <see cref="ChangeAsync"/> left in the context; a code taken meanwhile is a field error, a base code changed meanwhile a conflict.</summary>
    public async Task<WriteError?> SaveTrackedAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await WriterSaves.SaveUniqueAsync(db, cancellationToken, DuplicateCode);
        }
        catch (DbUpdateConcurrencyException)
        {
            return WriteError.Conflict(ChangedMeanwhileMessage);
        }
    }

    public async Task<WriteResult<BaseCode>> UpdateAsync(Guid id, SaveBaseCodeRequest request, CancellationToken cancellationToken)
    {
        var baseCode = await db.BaseCodes.Include(b => b.Values).Include(b => b.Belt).SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (baseCode is null)
        {
            return WriteError.NotFound;
        }

        if (RowVersions.IsStale(request.RowVersion, baseCode.RowVersion))
        {
            return WriteError.Conflict(StaleMessage);
        }

        if (request.CategoryId != baseCode.CategoryId && await db.Products.AnyAsync(p => p.BaseCodeId == id, cancellationToken))
        {
            return WriteError.Invalid("categoryId", "Stok kartı olan bir ana kodun kategorisi değiştirilemez.");
        }

        if (await ApplyAsync(request, baseCode, cancellationToken) is { } problem)
        {
            return problem;
        }

        return await SaveAsync(baseCode, cancellationToken);
    }

    /// <param name="keptProfileId">The profile the base code already has: it may stay even when it has become passive.</param>
    public async Task<Resolution> ResolveAsync(CodeScheme scheme, string code, Guid? keptProfileId, CancellationToken cancellationToken)
    {
        if (scheme != CodeScheme.Belt)
        {
            var canonical = CodeNormalizer.Normalize(code);
            return canonical.Length == 0 ? Refuse($"Ana kod gerekli ve en fazla {BaseCodeRules.CodeLength} karakter olabilir.") : new(canonical, null, null);
        }

        return BeltCodeParser.Parse(code, await profiles.GetAsync(cancellationToken)) switch
        {
            ParsedBeltCode { Profile.IsActive: false } belt when belt.Profile.Id != keptProfileId =>
                Refuse(PassiveMessage(belt.Profile)),
            ParsedBeltCode belt => new(belt.CanonicalCode, belt, null),
            InchDesignation inch => Refuse(InchMessage(inch)),
            BeltSizeQuery => Refuse(SizeQueryMessage),
            UnrecognizedBeltCode unrecognized => Refuse(unrecognized.Reason),
            _ => throw new InvalidOperationException("Unknown belt parse result."),
        };
    }

    private static Resolution Refuse(string problem) => new(null, null, problem);

    private async Task<WriteResult<BaseCode>> SaveAsync(BaseCode baseCode, CancellationToken cancellationToken)
    {
        try
        {
            return await WriterSaves.SaveUniqueAsync(db, cancellationToken, DuplicateCode) is { } problem ? problem : baseCode;
        }
        catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception, ProfileForeignKey))
        {
            return WriteError.Conflict(ProfileGoneMessage);
        }
        catch (DbUpdateConcurrencyException)
        {
            return WriteError.Conflict(StaleMessage);
        }
    }

    private async Task<WriteError?> ApplyAsync(SaveBaseCodeRequest request, BaseCode baseCode, CancellationToken cancellationToken)
    {
        var code = DefinitionRules.Text(request.Code, BaseCodeRules.CodeLength);
        if (code is null)
        {
            return WriteError.Invalid("code", $"Ana kod gerekli ve en fazla {BaseCodeRules.CodeLength} karakter olabilir.");
        }

        var category = await db.Categories.AsNoTracking().Include(c => c.Attributes).SingleOrDefaultAsync(c => c.Id == request.CategoryId, cancellationToken);
        if (category is null)
        {
            return WriteError.Invalid("categoryId", "Kategori bulunamadı.");
        }

        var resolved = await ResolveAsync(category.CodeScheme, code, baseCode.Belt?.ProfileId, cancellationToken);
        if (resolved.CanonicalCode is not { } canonical)
        {
            return WriteError.Invalid("code", resolved.Problem!);
        }

        if (resolved.Belt is not null && request.Values is { Count: > 0 })
        {
            return WriteError.Invalid("values", "Kayış kategorisinde ana kod özellik değeri almaz; ölçüler koddan okunur.");
        }

        var values = new List<BaseCodeValue>();
        foreach (var value in request.Values ?? [])
        {
            var attribute = category.Attributes.SingleOrDefault(a => a.Id == value.AttributeId);
            if (attribute is null)
            {
                return WriteError.Invalid("values", "Özellik bu kategorinin şablonunda yok.");
            }

            if (values.Any(v => v.AttributeId == attribute.Id))
            {
                return Refused(attribute, "özelliği birden çok kez girilmiş.");
            }

            if (attribute.ValueType == AttributeValueType.Number)
            {
                if (value.NumberValue is not { } number || Math.Abs(number) > BaseCodeRules.MaxNumber)
                {
                    return Refused(attribute, "için bir sayı girin.");
                }

                values.Add(new BaseCodeValue { BaseCodeId = baseCode.Id, AttributeId = attribute.Id, NumberValue = number });
            }
            else
            {
                var text = DefinitionRules.Text(value.TextValue, BaseCodeRules.TextValueLength);
                if (text is null)
                {
                    return Refused(attribute, $"için en fazla {BaseCodeRules.TextValueLength} karakterlik bir metin girin.");
                }

                values.Add(new BaseCodeValue { BaseCodeId = baseCode.Id, AttributeId = attribute.Id, TextValue = text });
            }
        }

        baseCode.Code = code;
        baseCode.CanonicalCode = canonical;
        baseCode.CategoryId = category.Id;

        // Values are matched by attribute (the key) so an unchanged one is not deleted and inserted again.
        foreach (var old in baseCode.Values.Where(o => values.All(v => v.AttributeId != o.AttributeId)).ToList())
        {
            baseCode.Values.Remove(old);
            db.BaseCodeValues.Remove(old);
        }

        foreach (var value in values)
        {
            var existing = baseCode.Values.SingleOrDefault(v => v.AttributeId == value.AttributeId);
            if (existing is null)
            {
                baseCode.Values.Add(value);
            }
            else
            {
                existing.NumberValue = value.NumberValue;
                existing.TextValue = value.TextValue;
            }
        }

        SetBelt(baseCode, resolved.Belt);

        // The values and the belt are the base code's too: a change of theirs alone moves its version.
        if (db.Entry(baseCode).State == EntityState.Unchanged)
        {
            db.Entry(baseCode).State = EntityState.Modified;
        }

        return null;
    }

    private static WriteError Refused(AttributeDefinition attribute, string problem) =>
        WriteError.Invalid("values", $"\"{attribute.Name}\" {problem}") with { AttributeId = attribute.Id };

    /// <summary>Writes, changes or removes the belt dimensions so they follow the code just read.</summary>
    private void SetBelt(BaseCode baseCode, ParsedBeltCode? belt)
    {
        if (belt is null)
        {
            if (baseCode.Belt is { } old)
            {
                db.BeltSpecs.Remove(old);
                baseCode.Belt = null;
            }

            return;
        }

        baseCode.Belt ??= new BeltSpec { BaseCodeId = baseCode.Id };
        baseCode.Belt.ProfileId = belt.Profile.Id;
        baseCode.Belt.ReferenceLengthMm = belt.ReferenceLengthMm;
        baseCode.Belt.RibCount = belt.RibCount;
        baseCode.Belt.WidthMm = belt.WidthMm;
    }
}
