using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Persistence;

/// <summary>
/// One entry of the affix dictionary (Ek Kod Sözlüğü): a token, where it is written, the category subtree and brand it
/// counts for, and the classes it puts into the key. <see cref="Token"/> is normalized and may end with one <c>#</c>
/// (one to four digits). <see cref="ClassCodes"/> is upper case, comma separated and sorted.
/// </summary>
internal sealed class AffixDefinition : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid CategoryId { get; set; }

    public Guid? BrandId { get; set; }

    public string Token { get; set; } = string.Empty;

    public AffixPosition Position { get; set; }

    public string ClassCodes { get; set; } = string.Empty;

    public AffixEffect Effect { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public AffixSource Source { get; set; } = AffixSource.Manual;

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public IReadOnlyList<string> Classes => SplitClasses(ClassCodes);

    public static IReadOnlyList<string> SplitClasses(string codes) =>
        codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// An affix of a card as the engine read it from the full code, in order. A null <see cref="AffixDefinitionId"/> is an
/// unclassified affix (Tanımsız Ek): the queue groups these. <see cref="ClassCodes"/> is a copy for display.
/// A child row of the card, so not <see cref="IAuditable"/>.
/// </summary>
internal sealed class ProductAffix
{
    public Guid ProductId { get; set; }

    public int Ordinal { get; set; }

    public string Token { get; set; } = string.Empty;

    public AffixPosition Position { get; set; }

    public Guid? AffixDefinitionId { get; set; }

    public string ClassCodes { get; set; } = string.Empty;

    public AffixEffect? Effect { get; set; }
}

/// <summary>Two classes that are conditionally equivalent (Sınıf İlişkisi), kept once: <see cref="ClassA"/> is the smaller in ordinal order.</summary>
internal sealed class EquivalenceClassRelation : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public string ClassA { get; set; } = string.Empty;

    public string ClassB { get; set; } = string.Empty;

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A base code alias (Ana Kod Eşi) of a category subtree. Full: the key uses <see cref="ToCode"/>. Conditional: the
/// key is kept and the two codes are conditionally equivalent. Both codes are normalized.
/// </summary>
internal sealed class BaseCodeAlias : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid CategoryId { get; set; }

    public string FromCode { get; set; } = string.Empty;

    public string ToCode { get; set; } = string.Empty;

    public BaseCodeAliasKind Kind { get; set; }

    public string? Note { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A base code rule of a category subtree: <c>68##</c> → <c>618##</c>; an alias of the same code wins over it.</summary>
internal sealed class BaseCodeRule : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid CategoryId { get; set; }

    public string FromPattern { get; set; } = string.Empty;

    public string ToPattern { get; set; } = string.Empty;

    public string? Note { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A card exception (Kart İstisnası) about two cards, kept once as an unordered pair: <see cref="ProductAId"/> is the
/// smaller id in SQL Server's uniqueidentifier order. It always wins over the keys.
/// </summary>
internal sealed class EquivalenceOverride : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid ProductAId { get; set; }

    public Guid ProductBId { get; set; }

    public EquivalenceOverrideKind Kind { get; set; }

    public string? Note { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>An equivalence group (Eşdeğer Grubu): cards of a category kept by hand that are the same product.</summary>
internal sealed class EquivalenceGroup : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Setting the name also sets <see cref="NameSearchKey"/>.</summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            NameSearchKey = SearchText.Fold(value, EquivalenceRules.GroupNameLength);
        }
    }

    public string NameSearchKey { get; private set; } = string.Empty;

    public string? Note { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// The one row that says which version of the dictionary, aliases, rules and category tree the keys follow. Every
/// change that can change a key raises <see cref="Version"/> in the same transaction; a card whose
/// <see cref="Product.KeyVersion"/> is lower is recomputed in the background.
/// </summary>
internal sealed class EquivalenceState
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    public long Version { get; set; }
}

/// <summary>
/// The highest version raised for one reach: the cards of <see cref="CategoryId"/> (null: every category) and of
/// <see cref="BrandId"/> (null: every brand). A card is pending when a reach newer than its
/// <see cref="Product.KeyVersion"/> covers it, so a change writes no card row itself (review 07 I1). One row per
/// pair, raised in place, so the table stays as small as the categories and brands ever changed (fix-round N1).
/// </summary>
internal sealed class EquivalenceReach
{
    public long Id { get; set; }

    public long Version { get; set; }

    public Guid? CategoryId { get; set; }

    public Guid? BrandId { get; set; }

    public DateTimeOffset ChangedAt { get; set; }
}
