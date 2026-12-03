namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>Where an affix (Ek Kod) is written: after the base code, before it, or as the series letters that are part of the base code (NU, UC, LM).</summary>
public enum AffixPosition
{
    Suffix = 1,
    Prefix = 2,
    Series = 3,
}

/// <summary>Whether an affix changes the product (Belirleyici Ek, its classes go into the key) or not (Nötr Ek).</summary>
public enum AffixEffect
{
    Neutral = 1,
    Determining = 2,
}

/// <summary>
/// How a card's full code was read (Ayrıştırma Durumu): not yet (Bekliyor), into an equivalence key (Ayrıştı),
/// not cleanly (Belirsiz: an unclassified affix, an ambiguous split or no base code), or not at all because its
/// category lists equivalents by hand or its base code was chosen by hand (Elle).
/// </summary>
public enum ParseStatus
{
    Pending = 0,
    Parsed = 1,
    Ambiguous = 2,
    Manual = 3,
}

/// <summary>A base code alias (Ana Kod Eşi): the same product (Tam, the key uses the target code) or a conditional one (Koşullu, the key is kept).</summary>
public enum BaseCodeAliasKind
{
    Full = 1,
    Conditional = 2,
}

/// <summary>What a card exception (Kart İstisnası) says about two cards: equivalent, not equivalent, or conditionally equivalent.</summary>
public enum EquivalenceOverrideKind
{
    Equivalent = 1,
    NotEquivalent = 2,
    Conditional = 3,
}

/// <summary>Where a dictionary entry came from: the owner's Excel list (loaded with the defaults) or typed in by hand.</summary>
public enum AffixSource
{
    Excel = 1,
    Manual = 2,
}

/// <summary>One entry of the affix dictionary (Ek Kod Sözlüğü).</summary>
public sealed record AffixDefinitionSummary(
    Guid Id,
    string Token,
    AffixPosition Position,
    Guid CategoryId,
    string CategoryName,
    Guid? BrandId,
    string? BrandName,
    IReadOnlyList<string> Classes,
    AffixEffect Effect,
    string? Description,
    bool IsActive,
    AffixSource Source,
    byte[] RowVersion);

/// <summary>
/// Adds or changes a dictionary entry. The token may end with one <c>#</c> (one to four digits, <c>G#</c>); a
/// determining entry needs at least one class; a series is always neutral. <paramref name="RowVersion"/> is the version
/// the editor opened: a change saved by someone else in between is refused with 409.
/// </summary>
public sealed record SaveAffixDefinitionRequest(
    string Token,
    AffixPosition Position,
    Guid CategoryId,
    Guid? BrandId,
    IReadOnlyList<string>? Classes,
    AffixEffect Effect,
    string? Description = null,
    bool IsActive = true,
    byte[]? RowVersion = null);

/// <summary>A group of the default dictionary the owner maps to a category, and the name it gets when it is opened.</summary>
public sealed record EquivalenceDefaultGroup(string Key, string Name, IReadOnlyList<string> Subcategories);

/// <summary>
/// Loads the default dictionary. <paramref name="Categories"/> maps each group key (<c>Rulman</c>,
/// <c>RulmanAksesuar</c>, <c>Lineer</c>, <c>Kayis</c>) to a category; a group without one is skipped, unless
/// <paramref name="CreateMissingRoots"/> opens it as a new root category. The subcategories of a group are opened
/// under its category when they are missing.
/// </summary>
public sealed record LoadEquivalenceDefaultsRequest(IReadOnlyDictionary<string, Guid>? Categories, bool CreateMissingRoots = false);

/// <summary>What the defaults did not load and why (an unmapped group, a brand the system does not have).</summary>
public sealed record SkippedDefault(string Group, string Item, string Reason);

public sealed record LoadEquivalenceDefaultsResult(
    int CategoriesAdded,
    int AffixesAdded,
    int ClassRelationsAdded,
    int BaseRulesAdded,
    int BaseAliasesAdded,
    IReadOnlyList<SkippedDefault> Skipped);

/// <summary>
/// An affix of a card's full code as the engine read it: the text, where it stood, whether the dictionary knows it
/// (an unknown one is a Tanımsız Ek), its classes and effect.
/// </summary>
public sealed record ProductAffixInfo(string Token, AffixPosition Position, bool IsDefined, IReadOnlyList<string> Classes, AffixEffect? Effect);

/// <summary>
/// The engine's state: the dictionary version, the cards still waiting for the background recompute (the
/// "Yeniden hesaplanıyor: n kart" badge) and the undefined affixes in the Tanımsız Ekler queue (one per root
/// category, position and text).
/// </summary>
public sealed record EquivalenceStatus(long Version, int PendingCards, int UndefinedAffixes);
