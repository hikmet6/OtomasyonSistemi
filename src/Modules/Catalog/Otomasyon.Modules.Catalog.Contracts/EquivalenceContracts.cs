using Otomasyon.SharedKernel;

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
/// category, position and text). <see cref="AmbiguousCards"/> counts the Belirsiz cards with no undefined affix (a base
/// code that reads two ways): the dictionary cannot settle them, the card must be written with a separator.
/// </summary>
public sealed record EquivalenceStatus(long Version, int PendingCards, int UndefinedAffixes, int AmbiguousCards = 0);

/// <summary>A class code the dictionary uses (there is no class table: a class is a code on dictionary entries) and how many entries carry it.</summary>
public sealed record EquivalenceClassInfo(string Code, int AffixCount);

/// <summary>Two classes that are conditionally equivalent (Sınıf İlişkisi), written in order.</summary>
public sealed record ClassRelationSummary(Guid Id, string ClassA, string ClassB, string? Note);

/// <summary>Adds a class relation; the order does not matter and both classes must be used in the dictionary.</summary>
public sealed record SaveClassRelationRequest(string ClassA, string ClassB, string? Note = null);

/// <summary>
/// A base-code pair (Ana Kod Eşi) under a category: Tam reads <paramref name="FromCode"/> as <paramref name="ToCode"/>
/// in the key, Koşullu only makes the two codes conditional equivalents.
/// </summary>
public sealed record BaseCodeAliasSummary(
    Guid Id, Guid CategoryId, string CategoryName, string FromCode, string ToCode, BaseCodeAliasKind Kind, string? Note, byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>A pair to save. <paramref name="RowVersion"/> is the version the editor opened; when the pair has changed since, the update is refused with 409.</summary>
public sealed record SaveBaseCodeAliasRequest(
    Guid CategoryId, string FromCode, string ToCode, BaseCodeAliasKind Kind, string? Note = null, byte[]? RowVersion = null);

/// <summary>A base-code rule (<c>68##</c> → <c>618##</c>): <c>#</c> is one digit, carried over in order; the pattern matches the whole code.</summary>
public sealed record BaseCodeRuleSummary(
    Guid Id, Guid CategoryId, string CategoryName, string FromPattern, string ToPattern, string? Note, byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>A rule to save. <paramref name="RowVersion"/> is the version the editor opened; when the rule has changed since, the update is refused with 409.</summary>
public sealed record SaveBaseCodeRuleRequest(Guid CategoryId, string FromPattern, string ToPattern, string? Note = null, byte[]? RowVersion = null);

/// <summary>A card exception (Kart İstisnası) between two cards, either way round.</summary>
public sealed record EquivalenceOverrideSummary(
    Guid Id, EquivalentProduct ProductA, EquivalentProduct ProductB, EquivalenceOverrideKind Kind, string? Note, byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>An exception to save. <paramref name="RowVersion"/> is the version the editor opened; when it has changed since, the update is refused with 409.</summary>
public sealed record SaveEquivalenceOverrideRequest(
    Guid ProductAId, Guid ProductBId, EquivalenceOverrideKind Kind, string? Note = null, byte[]? RowVersion = null);

/// <summary>An equivalence group (Eşdeğer Grubu): the cards of a category kept by hand that are equivalent.</summary>
public sealed record EquivalenceGroupSummary(Guid Id, string Name, string? Note, int MemberCount, byte[] RowVersion);

public sealed record SaveEquivalenceGroupRequest(string Name, string? Note = null, byte[]? RowVersion = null);

/// <summary>
/// The group's whole member list; only cards of a category kept by hand (Elle) may be members. <paramref name="Opened"/> are the
/// members the editor read; when the group has others since, the change is refused with 409.
/// </summary>
public sealed record SetEquivalenceGroupMembersRequest(IReadOnlyList<Guid> ProductIds, IReadOnlyList<Guid>? Opened = null);

/// <summary>A card in an equivalence list, with why it is there ("Aynı anahtar", "Sınıf ilişkisi …", "Kart istisnası", "Grup: …").</summary>
public sealed record EquivalentProduct(Guid Id, string InternalCode, string Designation, Guid BrandId, string Name, bool IsActive, string? Reason = null);

/// <summary>
/// A card's equivalents: the same key (exact), a conditional key or exception (conditional), its group.
/// <paramref name="Readings"/> is set only when the card's full code reads two ways (issue 08: <c>6082RS</c>): the
/// equivalents of each reading, which the panel draws as a group of its own.
/// </summary>
public sealed record ProductEquivalents(
    string? Key,
    ParseStatus Status,
    IReadOnlyList<EquivalentProduct> Exact,
    IReadOnlyList<EquivalentProduct> Conditional,
    IReadOnlyList<EquivalentProduct> Group,
    IReadOnlyList<EquivalentReading>? Readings = null);

/// <summary>One reading of a full code read two ways (<c>608 · 2RS</c>) with the cards of its key and of its conditional keys.</summary>
public sealed record EquivalentReading(
    string Label, string? Key, IReadOnlyList<EquivalentProduct> Exact, IReadOnlyList<EquivalentProduct> Conditional);

/// <summary>
/// An entry of the Tanımsız Ekler queue: an affix no dictionary entry matched, with the cards that carry it.
/// <paramref name="CategoryId"/> is the category all its cards are in, when they share one (null: several).
/// </summary>
public sealed record UndefinedAffix(
    string Token,
    AffixPosition Position,
    Guid? RootCategoryId,
    string? RootCategoryName,
    int CardCount,
    IReadOnlyList<string> Examples,
    IReadOnlyList<string> Brands,
    Guid? CategoryId = null,
    string? CategoryName = null);

/// <summary>
/// How the engine reads a full code (the live preview): base code as written, affixes, key, status and the reason when
/// it could not. <paramref name="DerivedCanonicalCode"/> is the canonical code of the base code a save takes (and opens
/// when the category lacks it); null when the save keeps the chosen base code.
/// <paramref name="Readings"/>: every reading when the base code can be cut in more than one place (issue 08, closes 07 R3).
/// </summary>
public sealed record DesignationPreview(
    ParseStatus Status,
    string? BaseCode,
    string? CanonicalBase,
    string? Key,
    IReadOnlyList<ProductAffixInfo> Affixes,
    string? Reason,
    string? DerivedCanonicalCode = null,
    IReadOnlyList<ReadingPreview>? Readings = null);

/// <summary>One reading of a full code that reads two ways: <c>608 · 2RS</c>, its base code, key (when parsed) and suffixes.</summary>
public sealed record ReadingPreview(
    string Label, string BaseCode, string? CanonicalBase, string? Key, IReadOnlyList<ProductAffixInfo> Affixes, ParseStatus Status);
