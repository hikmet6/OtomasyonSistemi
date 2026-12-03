using System.Text;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// Turns a base code into the canonical code its key uses: a full alias of the category or its ancestors first (the
/// deepest wins), then a rule (<c>68##</c> → <c>618##</c>). The result is not resolved again, so aliases never chain.
/// A conditional alias leaves the code as it is: it only makes the two codes conditionally equivalent.
/// </summary>
internal static class BaseCodeResolver
{
    public static string Resolve(string code, IReadOnlyList<Guid> chain, EquivalenceDictionary dictionary)
    {
        foreach (var categoryId in chain)
        {
            if (dictionary.Aliases.FirstOrDefault(a => a.Kind == BaseCodeAliasKind.Full && a.CategoryId == categoryId && a.FromCode == code) is { } alias)
            {
                return alias.ToCode;
            }
        }

        foreach (var categoryId in chain)
        {
            foreach (var rule in dictionary.Rules.Where(r => r.CategoryId == categoryId))
            {
                if (Apply(rule.FromPattern, rule.ToPattern, code) is { } result)
                {
                    return result;
                }
            }
        }

        return code;
    }

    /// <summary>Whether a rule can be saved: the same number of <c>#</c> on both sides, at least one.</summary>
    public static bool IsValidRule(string from, string to)
    {
        var count = from.Count(c => c == '#');
        return count > 0 && count == to.Count(c => c == '#') && from != to;
    }

    /// <summary>The code the rule writes, or null when the pattern does not match the whole code.</summary>
    public static string? Apply(string from, string to, string code)
    {
        if (code.Length != from.Length)
        {
            return null;
        }

        var digits = new Queue<char>();
        for (var i = 0; i < from.Length; i++)
        {
            if (from[i] == '#')
            {
                if (!char.IsAsciiDigit(code[i]))
                {
                    return null;
                }

                digits.Enqueue(code[i]);
            }
            else if (from[i] != code[i])
            {
                return null;
            }
        }

        var result = new StringBuilder(to.Length);
        foreach (var c in to)
        {
            result.Append(c == '#' ? digits.Dequeue() : c);
        }

        return result.ToString();
    }
}
