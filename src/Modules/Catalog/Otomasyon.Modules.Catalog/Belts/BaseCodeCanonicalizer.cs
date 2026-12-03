using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// The canonical code of a base code by its category's code scheme: a standard code is normalized
/// (<see cref="CodeNormalizer"/>); a belt code is parsed (<see cref="BeltCodeParser"/>) and its canonical code and
/// dimensions come from the parse. Kept apart from the endpoint so the base-code writing rules can move as one call.
/// </summary>
internal sealed class BaseCodeCanonicalizer(BeltProfileSource profiles)
{
    /// <summary>The canonical code, the belt read from the code (belt scheme only), or the Turkish reason the code is refused.</summary>
    public sealed record Resolution(string? CanonicalCode, ParsedBeltCode? Belt, string? Problem);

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

    public const string SizeQueryMessage = "Bu bir ölçü sorgusu (üst genişlik × uzunluk), ana kod değil; profil ve uzunluk yazın (ör. B 1350 Li).";

    public static string InchMessage(InchDesignation inch) =>
        $"\"{inch.Text}\" bir inç gösterimi, ana kod olamaz; bunu metrik kartın Alternatif Kod (İnç gösterimi) olarak girin.";

    public static string PassiveMessage(BeltProfileInfo profile) => $"{profile.Code} profili pasif; yeni ana kodda kullanılamaz.";

    private static Resolution Refuse(string problem) => new(null, null, problem);
}
