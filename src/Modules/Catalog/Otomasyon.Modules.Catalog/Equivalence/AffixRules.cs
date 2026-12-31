using System.Text.RegularExpressions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>A dictionary entry as checked: the normalized token and the sorted, upper-case classes.</summary>
internal sealed record CheckedAffix(string Token, IReadOnlyList<string> Classes)
{
    public string ClassCodes => string.Join(',', Classes);
}

/// <summary>
/// The rules of a dictionary entry (Ek Kod Sözlüğü), shared by the endpoints and the default files: a token of
/// letters and digits that may end with one <c>#</c>, no all-digit token without a brand, a series always neutral
/// and without classes, a determining entry with at least one class.
/// </summary>
internal static partial class AffixRules
{
    [GeneratedRegex(@"^[A-Z0-9]+#?$", RegexOptions.CultureInvariant)]
    private static partial Regex TokenFormat();

    [GeneratedRegex(@"^[A-Z0-9]+(-[A-Z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassFormat();

    public static string NormalizeClass(string text) => CodeNormalizer.UpperTrimmed(text);

    /// <summary>The checked entry, or the field and the Turkish message of the first broken rule.</summary>
    public static (CheckedAffix? Affix, string? Field, string? Message) Check(
        string? token, AffixPosition position, bool hasBrand, IEnumerable<string>? classes, AffixEffect effect)
    {
        var normalized = CodeNormalizer.Normalize(token);
        if (normalized.Length is 0 or > EquivalenceRules.TokenLength || !TokenFormat().IsMatch(normalized) || normalized == "#")
        {
            return Fail("token", $"Jeton gerekli; en fazla {EquivalenceRules.TokenLength} harf (A-Z) ve rakam olabilir, yalnızca sonda bir # (1-4 rakam) içerebilir.");
        }

        if (!hasBrand && normalized.TrimEnd('#').All(char.IsAsciiDigit))
        {
            return Fail("brandId", "Yalnızca rakamdan oluşan bir ek bir markaya bağlanmalı (ör. PRS için 3).");
        }

        if (!Enum.IsDefined(position))
        {
            return Fail("position", "Konum Sonek, Önek ya da Seri olmalı.");
        }

        if (!Enum.IsDefined(effect))
        {
            return Fail("effect", "Etki Nötr ya da Belirleyici olmalı.");
        }

        var list = new List<string>();
        foreach (var text in classes ?? [])
        {
            var code = NormalizeClass(text);
            if (code.Length is 0 or > EquivalenceRules.ClassLength || !ClassFormat().IsMatch(code))
            {
                return Fail("classes", $"Sınıf kodu en fazla {EquivalenceRules.ClassLength} harf (A-Z), rakam ve aradaki tirelerden oluşmalı (ör. MUHUR-2).");
            }

            if (!list.Contains(code))
            {
                list.Add(code);
            }
        }

        if (list.Count > EquivalenceRules.MaxClasses)
        {
            return Fail("classes", $"Bir ek en fazla {EquivalenceRules.MaxClasses} sınıf taşıyabilir.");
        }

        if (position == AffixPosition.Series && (effect != AffixEffect.Neutral || list.Count > 0))
        {
            return Fail("effect", "Seri öneki ana kodun parçasıdır: etkisi Nötr olur ve sınıf taşımaz.");
        }

        if (position == AffixPosition.Series && normalized.EndsWith('#'))
        {
            return Fail("token", "Seri önekinde # kullanılamaz.");
        }

        if (effect == AffixEffect.Determining && list.Count == 0)
        {
            return Fail("classes", "Belirleyici ek en az bir sınıf taşımalı.");
        }

        list.Sort(StringComparer.Ordinal);
        return (new CheckedAffix(normalized, list), null, null);
    }

    private static (CheckedAffix?, string?, string?) Fail(string field, string message) => (null, field, message);
}
