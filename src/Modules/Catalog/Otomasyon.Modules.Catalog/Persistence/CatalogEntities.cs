using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Persistence;

/// <summary>A unit of measure (Birim) such as Adet or Metre.</summary>
internal sealed class Unit : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>
    /// Setting the name also sets <see cref="NameSearchKey"/>. A bulk update (ExecuteUpdate or raw SQL) bypasses this
    /// setter and must set the search key too.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            NameSearchKey = SearchText.Fold(value, DefinitionRules.NameLength);
        }
    }

    /// <summary>The folded name (<see cref="SearchText.Fold(string?, int)"/>) that name searches and name uniqueness compare.</summary>
    public string NameSearchKey { get; private set; } = string.Empty;

    public string Symbol { get; set; } = string.Empty;

    /// <summary>Whether stock quantities in this unit may be fractional (up to three decimals); units older than the flag were set to true.</summary>
    public bool AllowsFraction { get; set; }

    /// <summary>Moves with every edit of the row; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A brand (Marka): the maker of a stock card.</summary>
internal sealed class Brand : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>
    /// Setting the name also sets <see cref="NameSearchKey"/>. A bulk update (ExecuteUpdate or raw SQL) bypasses this
    /// setter and must set the search key too.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            NameSearchKey = SearchText.Fold(value, DefinitionRules.NameLength);
        }
    }

    /// <summary>The folded name (<see cref="SearchText.Fold(string?, int)"/>) that name searches and name uniqueness compare.</summary>
    public string NameSearchKey { get; private set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    /// <summary>Moves with every edit of the row; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A node of the category tree; its prefix starts the internal codes of its products.</summary>
internal sealed class Category : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid? ParentId { get; set; }

    /// <summary>
    /// Setting the name also sets <see cref="NameSearchKey"/>. A bulk update (ExecuteUpdate or raw SQL) bypasses this
    /// setter and must set the search key too.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            NameSearchKey = SearchText.Fold(value, DefinitionRules.NameLength);
        }
    }

    /// <summary>The folded name (<see cref="SearchText.Fold(string?, int)"/>) that name searches and name uniqueness compare.</summary>
    public string NameSearchKey { get; private set; } = string.Empty;

    /// <summary>Upper case letters and digits, like <c>RLM</c>.</summary>
    public string CodePrefix { get; set; } = string.Empty;

    public bool TracksStorageCondition { get; set; }

    /// <summary>Whether stock entries of the category's cards may carry an (always optional) lot number.</summary>
    public bool AllowsLotNumber { get; set; }

    /// <summary>How many months of sales to keep in stock; null when the category takes it from above (<see cref="CategoryTargetMonths"/>).</summary>
    public int? TargetMonths { get; set; }

    public EquivalenceMode EquivalenceMode { get; set; } = EquivalenceMode.Automatic;

    /// <summary>How the base codes of the category are read; not inherited by subcategories. Fixed once the category has base codes.</summary>
    public CodeScheme CodeScheme { get; set; }

    public List<AttributeDefinition> Attributes { get; set; } = [];

    /// <summary>Moves with every edit of the category or its template; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>The last internal-code number given in a category; only ever changed by one atomic UPDATE.</summary>
internal sealed class CategoryCounter
{
    public Guid CategoryId { get; set; }

    public int LastNumber { get; set; }
}

/// <summary>One attribute of a category template.</summary>
internal sealed class AttributeDefinition
{
    public Guid Id { get; set; }

    public Guid CategoryId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Unit { get; set; }

    public AttributeValueType ValueType { get; set; }

    public bool IncludedInBaseCode { get; set; }

    public bool IsSearchable { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Which bearing size a number attribute holds; <see cref="AttributeSizeRole.None"/> for any other.</summary>
    public AttributeSizeRole SizeRole { get; set; }
}

/// <summary>A base code (Ana Kod): the brand-independent code with its dimensions, kept once.</summary>
internal sealed class BaseCode : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>The code as the user wrote it.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The normalized code; no two base codes of a category share it.</summary>
    public string CanonicalCode { get; set; } = string.Empty;

    public Guid CategoryId { get; set; }

    public List<BaseCodeValue> Values { get; set; } = [];

    /// <summary>The belt dimensions, for a base code of a belt category only.</summary>
    public BeltSpec? Belt { get; set; }

    /// <summary>Moves with every edit of the base code, its values or its belt; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>The value a base code has for one attribute; numbers are indexed so they can be searched by range.</summary>
internal sealed class BaseCodeValue
{
    public Guid BaseCodeId { get; set; }

    public Guid AttributeId { get; set; }

    public decimal? NumberValue { get; set; }

    public string? TextValue { get; set; }
}

/// <summary>A stock card (Stok Kartı): one brand-specific product with its internal code.</summary>
internal sealed class Product : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Given by the system from the category prefix, like <c>RLM-000123</c>; never changes.</summary>
    public string InternalCode { get; set; } = string.Empty;

    public Guid CategoryId { get; set; }

    public Guid? BaseCodeId { get; set; }

    public Guid BrandId { get; set; }

    /// <summary>The full code (Tam Kod) as written, like <c>6004 ZZ C3</c>.</summary>
    public string Designation { get; set; } = string.Empty;

    public string NormalizedDesignation { get; set; } = string.Empty;

    /// <summary>
    /// Setting the name also sets <see cref="NameSearchKey"/>. A bulk update (ExecuteUpdate or raw SQL) bypasses this
    /// setter and must set the search key too.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            NameSearchKey = SearchText.Fold(value, ProductRules.NameLength);
        }
    }

    /// <summary>The folded name (<see cref="SearchText.Fold(string?, int)"/>) that name searches and name uniqueness compare.</summary>
    public string NameSearchKey { get; private set; } = string.Empty;

    public Guid UnitId { get; set; }

    public TrackingType TrackingType { get; set; }

    public Guid? PreferredSupplierId { get; set; }

    public decimal? ListPrice { get; set; }

    public string? Currency { get; set; }

    public string? Note { get; set; }

    /// <summary>A passive card is still found by searches but closed to new stock entries.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Changes on every save by the card writer (<see cref="Writing.ProductWriter"/>); an editor that opened an older
    /// version is refused. The engine's own writes (recompute, group membership) leave it alone.
    /// </summary>
    public byte[] RowVersion { get; set; } = [];

    public List<ProductBarcode> Barcodes { get; set; } = [];

    public List<ProductAltCode> AltCodes { get; set; } = [];

    public List<ProductUnitLink> Units { get; set; } = [];

    public List<ProductLocationLevel> LocationLevels { get; set; } = [];

    /// <summary>The equivalence key (Eşdeğerlik Anahtarı), like <c>6204|C3+KAPAK-2</c>; null unless <see cref="ParseStatus"/> is Parsed.</summary>
    public string? EquivalenceKey { get; set; }

    /// <summary>The canonical base code the key starts with (<c>61806</c> for a card written <c>6806</c>).</summary>
    public string? EquivalenceBase { get; set; }

    /// <summary>The root of the card's category: the same key is equivalent only under the same root.</summary>
    public Guid? EquivalenceRootCategoryId { get; set; }

    public ParseStatus ParseStatus { get; set; }

    /// <summary>The <see cref="EquivalenceState.Version"/> the key was computed with; a lower one waits for the recompute.</summary>
    public long KeyVersion { get; set; }

    /// <summary>The equivalence group (Eşdeğer Grubu) of a card in a category kept by hand; written by the group endpoint only.</summary>
    public Guid? EquivalenceGroupId { get; set; }

    public List<ProductAffix> Affixes { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A barcode; it is unique across all cards.</summary>
internal sealed class ProductBarcode
{
    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    public string Barcode { get; set; } = string.Empty;
}

/// <summary>An alternative code (OEM, old code, supplier code, inch notation), kept as written and normalized.</summary>
internal sealed class ProductAltCode
{
    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string NormalizedCode { get; set; } = string.Empty;

    public AltCodeKind Kind { get; set; }
}

/// <summary>An additional unit of a product with its factor to the base unit.</summary>
internal sealed class ProductUnitLink
{
    public Guid ProductId { get; set; }

    public Guid UnitId { get; set; }

    public decimal Factor { get; set; }
}

/// <summary>The minimum and maximum stock wanted at one location.</summary>
internal sealed class ProductLocationLevel
{
    public Guid ProductId { get; set; }

    public Guid BranchId { get; set; }

    public decimal? Min { get; set; }

    public decimal? Max { get; set; }
}

/// <summary>
/// A belt profile (Kayış Profili): the cross-section a belt base code is made of. Once a base code uses it, its code,
/// kind, default length type and offsets stay fixed, because the base codes' canonical codes and reference lengths come from them.
/// </summary>
internal sealed class BeltProfile : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>The code as written, like <c>SPC</c> or <c>8M</c>.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The normalized code (<see cref="CodeNormalizer"/>) the parser matches; unique within the company.</summary>
    public string CanonicalCode { get; set; } = string.Empty;

    public BeltKind Kind { get; set; }

    public BeltStructure? Structure { get; set; }

    public decimal? TopWidthMm { get; set; }

    public decimal? HeightMm { get; set; }

    /// <summary>The length type base codes of this profile are kept in; empty for timing (pitch length) and poly-V (never converted).</summary>
    public BeltLengthType? DefaultLengthType { get; set; }

    /// <summary>Lw − Li in millimetres; empty until the owner enters it.</summary>
    public decimal? EffectiveOffsetMm { get; set; }

    /// <summary>La − Li in millimetres; empty until the owner enters it.</summary>
    public decimal? OuterOffsetMm { get; set; }

    /// <summary>A passive profile is refused for new base codes but still read in searches.</summary>
    public bool IsActive { get; set; } = true;

    public string? Note { get; set; }

    /// <summary>Changes on every save; an editor that opened an older version is refused.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// Two conditionally equivalent belt profiles (B≈BX, SPB≈XPB), kept once as an unordered pair: <see cref="ProfileAId"/>
/// is the smaller id in SQL Server's uniqueidentifier order. Data only for now; the equivalence work reads it.
/// A link row like <see cref="BaseCodeValue"/>, so not <see cref="IAuditable"/>.
/// </summary>
internal sealed class BeltProfileEquivalence
{
    public Guid ProfileAId { get; set; }

    public Guid ProfileBId { get; set; }
}

/// <summary>
/// The belt dimensions of a base code in a belt category, read from its code. <see cref="ReferenceLengthMm"/> is in
/// the profile's default length type; searches by size go through the (profile, reference length) index.
/// A child row like <see cref="BaseCodeValue"/>, so not <see cref="IAuditable"/>.
/// </summary>
internal sealed class BeltSpec
{
    public Guid BaseCodeId { get; set; }

    public Guid ProfileId { get; set; }

    public BeltProfile? Profile { get; set; }

    public int ReferenceLengthMm { get; set; }

    /// <summary>Poly-V only.</summary>
    public int? RibCount { get; set; }

    /// <summary>Timing only.</summary>
    public int? WidthMm { get; set; }
}
