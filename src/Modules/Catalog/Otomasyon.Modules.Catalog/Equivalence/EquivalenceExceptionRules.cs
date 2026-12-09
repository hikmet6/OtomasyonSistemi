using System.Data.SqlTypes;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The card exception and equivalence group rules, shared by the screens (<see cref="EquivalenceExceptionEndpoints"/>) and
/// the Excel templates (issue 13). Pure: the caller loads the cards and the dictionary.
/// </summary>
internal static class EquivalenceExceptionRules
{
    /// <summary>The two ids in the database's order (the check constraint compares them as SQL Server does).</summary>
    public static (Guid A, Guid B) Ordered(Guid a, Guid b) => new SqlGuid(a).CompareTo(new SqlGuid(b)) < 0 ? (a, b) : (b, a);

    /// <summary>Checks the request against the cards that exist and, when it is fine, copies it onto the pair.</summary>
    public static (string Field, string Message)? ApplyOverride(SaveEquivalenceOverrideRequest request, EquivalenceOverride pair, IReadOnlySet<Guid> existingCards)
    {
        if (request.ProductAId == request.ProductBId)
        {
            return ("productBId", "Bir kart kendisiyle istisna olamaz.");
        }

        foreach (var (field, id) in new[] { ("productAId", request.ProductAId), ("productBId", request.ProductBId) })
        {
            if (!existingCards.Contains(id))
            {
                return (field, "Stok kartı bulunamadı.");
            }
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return ("kind", "Tür Eşdeğer, Değil ya da Koşullu olmalı.");
        }

        var (note, problem) = EquivalenceTableRules.Note(request.Note);
        if (problem is not null)
        {
            return ("note", problem);
        }

        (pair.ProductAId, pair.ProductBId) = Ordered(request.ProductAId, request.ProductBId);
        pair.Kind = request.Kind;
        pair.Note = note;
        return null;
    }

    public static (string Field, string Message)? ApplyGroup(SaveEquivalenceGroupRequest request, EquivalenceGroup group)
    {
        var name = DefinitionRules.Text(request.Name, EquivalenceRules.GroupNameLength);
        if (name is null)
        {
            return ("name", $"Ad gerekli ve en fazla {EquivalenceRules.GroupNameLength} karakter olabilir.");
        }

        var (note, problem) = EquivalenceTableRules.Note(request.Note);
        if (problem is not null)
        {
            return ("note", problem);
        }

        group.Name = name;
        group.Note = note;
        return null;
    }

    /// <summary>Only cards of a category kept by hand (Elle, on the card's category or above it) join a group.</summary>
    public static bool MayJoin(EquivalenceDictionary dictionary, Guid categoryId) =>
        dictionary.Category(categoryId) is not null && dictionary.IsManual(categoryId);

    public static string Automatic(string internalCode) =>
        $"{internalCode} kartının kategorisi eşdeğerliği otomatik buluyor; gruba yalnızca Elle kategorilerin kartları girer.";

    public static string Elsewhere(string internalCode, string group) => $"{internalCode} kartı \"{group}\" grubunda; önce oradan çıkarın.";
}
