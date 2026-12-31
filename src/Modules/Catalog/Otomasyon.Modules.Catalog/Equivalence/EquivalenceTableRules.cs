using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The class relation, base-code pair and base-code rule checks of the screens (<see cref="EquivalenceTableEndpoints"/>);
/// the first two are the Excel templates' too (issue 13). Pure: the caller supplies the classes the dictionary uses and the category's other pairs.
/// </summary>
internal static class EquivalenceTableRules
{
    /// <summary>The relation in order (low, high) with its note, or the field and Turkish reason it is refused.</summary>
    public static (string Low, string High, string? Note, string? Field, string? Message) Relation(SaveClassRelationRequest request, IReadOnlySet<string> usedClasses)
    {
        var a = AffixRules.NormalizeClass(request.ClassA ?? string.Empty);
        var b = AffixRules.NormalizeClass(request.ClassB ?? string.Empty);
        if (a.Length == 0 || a.Length > EquivalenceRules.ClassLength)
        {
            return Refuse("classA", "Birinci sınıf gerekli.");
        }

        if (b.Length == 0 || b.Length > EquivalenceRules.ClassLength)
        {
            return Refuse("classB", "İkinci sınıf gerekli.");
        }

        if (a == b)
        {
            return Refuse("classB", "Bir sınıf kendisiyle ilişkilendirilemez.");
        }

        foreach (var (field, code) in new[] { ("classA", a), ("classB", b) })
        {
            if (!usedClasses.Contains(code))
            {
                return Refuse(field, $"{code} sınıfı sözlükte hiçbir ekte geçmiyor; önce sözlükte bir eke verin.");
            }
        }

        if (Note(request.Note) is { Problem: { } problem })
        {
            return Refuse("note", problem);
        }

        var (low, high) = string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
        return (low, high, Note(request.Note).Value, null, null);

        static (string, string, string?, string?, string?) Refuse(string field, string message) => (string.Empty, string.Empty, null, field, message);
    }

    /// <summary>
    /// The pair's normalized codes with its note, or the refusal: both codes normalized and different, no chain with
    /// another pair of the category (<paramref name="others"/>, the pair itself left out), not already a pair either way.
    /// </summary>
    public static (string From, string To, string? Note, string? Field, string? Message) Alias(
        SaveBaseCodeAliasRequest request, IEnumerable<(string From, string To)> others)
    {
        if (!Enum.IsDefined(request.Kind))
        {
            return Refuse("kind", "Tür Tam ya da Koşullu olmalı.");
        }

        var from = CodeNormalizer.Normalize(request.FromCode);
        var to = CodeNormalizer.Normalize(request.ToCode);
        if (from.Length == 0 || from.Length > EquivalenceRules.BaseLength)
        {
            return Refuse("fromCode", $"Ana kod gerekli ve en fazla {EquivalenceRules.BaseLength} karakter olabilir.");
        }

        if (to.Length == 0 || to.Length > EquivalenceRules.BaseLength)
        {
            return Refuse("toCode", $"Eş kod gerekli ve en fazla {EquivalenceRules.BaseLength} karakter olabilir.");
        }

        if (from == to)
        {
            return Refuse("toCode", "Bir ana kod kendisinin eşi olamaz.");
        }

        var list = others.ToList();
        if (list.Any(o => o.From == to && o.To == from))
        {
            return Refuse("fromCode", "Bu iki kod zaten eş (ters yönde).");
        }

        if (Chained(from, to, list) is { } chained)
        {
            return Refuse("toCode", $"Eşler zincirlenemez: bu kategoride zaten {chained.From} → {chained.To} var; eşi doğrudan son koda yazın.");
        }

        if (Note(request.Note) is { Problem: { } problem })
        {
            return Refuse("note", problem);
        }

        return (from, to, Note(request.Note).Value, null, null);

        static (string, string, string?, string?, string?) Refuse(string field, string message) => (string.Empty, string.Empty, null, field, message);
    }

    /// <summary>The pair of the category (<paramref name="others"/>) that <paramref name="from"/> → <paramref name="to"/> would chain with, or null: pairs are never followed twice.</summary>
    public static (string From, string To)? Chained(string from, string to, IEnumerable<(string From, string To)> others) =>
        others.FirstOrDefault(o => o.From == to || o.To == from) is { From.Length: > 0 } chained ? chained : null;

    /// <summary>The rule's normalized patterns with its note, or the refusal: both patterns filled, different and with as many <c>#</c>.</summary>
    public static (string From, string To, string? Note, string? Field, string? Message) Rule(SaveBaseCodeRuleRequest request)
    {
        var from = CodeNormalizer.Normalize(request.FromPattern);
        var to = CodeNormalizer.Normalize(request.ToPattern);
        if (from.Length == 0 || from.Length > EquivalenceRules.PatternLength)
        {
            return Refuse("fromPattern", $"Desen gerekli ve en fazla {EquivalenceRules.PatternLength} karakter olabilir.");
        }

        if (to.Length == 0 || to.Length > EquivalenceRules.PatternLength)
        {
            return Refuse("toPattern", $"Desen gerekli ve en fazla {EquivalenceRules.PatternLength} karakter olabilir.");
        }

        if (!BaseCodeResolver.IsValidRule(from, to))
        {
            return Refuse("toPattern", "İki desende de aynı sayıda # (bir rakam) olmalı ve desenler farklı olmalı (ör. 68## → 618##).");
        }

        if (Note(request.Note) is { Problem: { } problem })
        {
            return Refuse("note", problem);
        }

        return (from, to, Note(request.Note).Value, null, null);

        static (string, string, string?, string?, string?) Refuse(string field, string message) => (string.Empty, string.Empty, null, field, message);
    }

    public static (string? Value, string? Problem) Note(string? text)
    {
        var note = text?.Trim();
        return note?.Length > EquivalenceRules.NoteLength
            ? (null, $"Not en fazla {EquivalenceRules.NoteLength} karakter olabilir.")
            : (string.IsNullOrEmpty(note) ? null : note, null);
    }
}
