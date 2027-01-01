using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>How the stock of a product is followed: not at all, by lot (Parti) or by serial number.</summary>
public enum TrackingType
{
    None = 0,
    Lot = 1,
    Serial = 2,
}

/// <summary>
/// Whether the equivalents (Eşdeğer) of a category's products are worked out by rules or listed by hand.
/// Only kept as a setting for now; its behavior comes with the equivalence work.
/// </summary>
public enum EquivalenceMode
{
    Automatic = 1,
    Manual = 2,
}

/// <summary>Whether a category attribute holds a number (searchable by range) or a text.</summary>
public enum AttributeValueType
{
    Number = 1,
    Text = 2,
}

/// <summary>What an alternative code of a product is.</summary>
public enum AltCodeKind
{
    Oem = 1,
    Old = 2,
    Supplier = 3,
    Inch = 4,
    Other = 5,
}

/// <summary>
/// How the base codes of a category are read. A standard code is only normalized; a belt code (Kayış) is
/// parsed into profile and length, and its canonical form comes from that.
/// </summary>
public enum CodeScheme
{
    Standard = 0,
    Belt = 1,
}

/// <summary>The kind of a belt profile (Kayış Profili): classic and narrow V belts, timing (triger) and poly-V belts.</summary>
public enum BeltKind
{
    Classic = 1,
    Narrow = 2,
    Timing = 3,
    PolyV = 4,
}

/// <summary>Whether a V belt profile is plain (Düz) or cogged (Dişli).</summary>
public enum BeltStructure
{
    Plain = 1,
    Cogged = 2,
}

/// <summary>The reference a V belt length is measured on (Uzunluk Tipi): inside (Li), effective (Lw, also written Ld) or outside (La).</summary>
public enum BeltLengthType
{
    Li = 1,
    Lw = 2,
    La = 3,
}

/// <summary>Permission keys owned by the Catalog module; the price key belongs to the future Inventory module's namespace.</summary>
public static class CatalogPermissions
{
    public const string ProductsView = "Catalog.Products.View";
    public const string ProductsManage = "Catalog.Products.Manage";

    /// <summary>Category, brand and unit definitions.</summary>
    public const string DefinitionsManage = "Catalog.Definitions.Manage";

    /// <summary>Seeing the list price; without it the price comes back as null. The same key as <c>InventoryPermissions.PriceView</c>; the Inventory module registers its definition (issue 10).</summary>
    public const string PriceView = "Inventory.Price.View";

    /// <summary>The equivalence tables, the undefined-affix queue, the parse preview and the recompute status.</summary>
    public const string EquivalenceView = "Catalog.Equivalence.View";

    /// <summary>Changing the dictionary, class relations, base code aliases and rules; loading the defaults; a full recompute.</summary>
    public const string EquivalenceManage = "Catalog.Equivalence.Manage";

    /// <summary>Card exceptions and equivalence groups, membership included.</summary>
    public const string EquivalenceExceptionsManage = "Catalog.EquivalenceExceptions.Manage";

    // Issue 13: Excel import (on its own the right to write with the template) and export (with the list's view permission).
    public const string ProductsImport = "Catalog.Products.Import";
    public const string ProductsExport = "Catalog.Products.Export";
    public const string DefinitionsImport = "Catalog.Definitions.Import";
    public const string DefinitionsExport = "Catalog.Definitions.Export";
    public const string EquivalenceImport = "Catalog.Equivalence.Import";
    public const string EquivalenceExport = "Catalog.Equivalence.Export";
    public const string EquivalenceExceptionsImport = "Catalog.EquivalenceExceptions.Import";
    public const string EquivalenceExceptionsExport = "Catalog.EquivalenceExceptions.Export";
}

/// <summary>Currencies a list price can be in.</summary>
public static class Currencies
{
    public static readonly IReadOnlyList<string> All = ["TRY", "USD", "EUR"];
}

/// <summary>A unit (Birim). <paramref name="AllowsFraction"/>: stock quantities in it may have up to three decimals (metre, kg); otherwise they are whole.</summary>
public sealed record UnitSummary(Guid Id, string Name, string Symbol, bool AllowsFraction = false, byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>
/// A unit to save. The request is the whole unit: <paramref name="AllowsFraction"/> left out means false, so a caller that
/// does not know the field (a future import) must send the current value or it clears the mark. <paramref name="RowVersion"/> is
/// the version the editor opened; when the unit has changed since, the update is refused with 409.
/// </summary>
public sealed record SaveUnitRequest(string Name, string Symbol, bool AllowsFraction = false, byte[]? RowVersion = null);

public sealed record BrandSummary(Guid Id, string Name, bool IsActive, byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>Creates or changes a brand. <paramref name="RowVersion"/> is the version the editor opened; when the brand has changed since, the update is refused with 409.</summary>
public sealed record SaveBrandRequest(string Name, bool IsActive = true, byte[]? RowVersion = null);

/// <summary>
/// Which size of a bearing a number attribute holds (Ölçü rolü, issue 08): the search compares base codes by these
/// (layer 5 "Aynı ebat" and the size search <c>20x47x14</c>). At most one attribute of a category has each role.
/// </summary>
public enum AttributeSizeRole
{
    None = 0,

    /// <summary>Bore, d (İç çap).</summary>
    Bore = 1,

    /// <summary>Outer diameter, D (Dış çap).</summary>
    Outer = 2,

    /// <summary>Width, B (Genişlik).</summary>
    Width = 3,
}

/// <summary>One attribute of a category's template (Özellik Şablonu).</summary>
public sealed record AttributeDefinitionInfo(
    Guid Id,
    string Name,
    string? Unit,
    AttributeValueType ValueType,
    bool IncludedInBaseCode,
    bool IsSearchable,
    AttributeSizeRole SizeRole = AttributeSizeRole.None);

/// <summary>An attribute row of a category save: a null <paramref name="Id"/> adds an attribute, a known one keeps (and renames) it.</summary>
/// <remarks>
/// <paramref name="SizeRole"/> is for a number attribute only. Like every field of the request it is the whole state:
/// left out, it is <see cref="AttributeSizeRole.None"/> and clears the role, so a caller that does not know the field (a
/// future import, issue 13) must send the current value.
/// </remarks>
public sealed record SaveAttributeRequest(
    Guid? Id,
    string Name,
    string? Unit,
    AttributeValueType ValueType,
    bool IncludedInBaseCode,
    bool IsSearchable,
    AttributeSizeRole SizeRole = AttributeSizeRole.None);

/// <remarks><paramref name="TargetMonths"/> is the category's own value; null when it takes it from above (<see cref="CategoryTargetMonths"/>).</remarks>
public sealed record CategorySummary(
    Guid Id,
    Guid? ParentId,
    string Name,
    string CodePrefix,
    bool TracksStorageCondition,
    int? TargetMonths,
    EquivalenceMode EquivalenceMode,
    IReadOnlyList<AttributeDefinitionInfo> Attributes,
    CodeScheme CodeScheme = CodeScheme.Standard,
    bool AllowsLotNumber = false,
    byte[]? RowVersion = null);

/// <summary>
/// Creates or changes a category with its whole attribute template; the attribute list replaces the old one
/// in the given order. The code prefix (2-6 characters, letters and digits) cannot change once the category has products;
/// the code scheme cannot change once it has base codes.
/// </summary>
/// <remarks><paramref name="AllowsLotNumber"/>: stock entries of the category's cards may carry an optional lot number (owner ruling S3: bearings). Like every field of
/// the request it is the whole state: left out, it is false and clears the switch. <paramref name="TargetMonths"/> (0 to 120)
/// works the same way: left out, the category has none of its own and takes it from above (<see cref="CategoryTargetMonths"/>). 0 keeps no stock.
/// <paramref name="RowVersion"/> is the version the editor opened; when the category or its template has changed since, the update is refused with 409.</remarks>
public sealed record SaveCategoryRequest(
    string Name,
    string CodePrefix,
    Guid? ParentId = null,
    bool TracksStorageCondition = false,
    int? TargetMonths = null,
    EquivalenceMode EquivalenceMode = EquivalenceMode.Automatic,
    IReadOnlyList<SaveAttributeRequest>? Attributes = null,
    CodeScheme CodeScheme = CodeScheme.Standard,
    bool AllowsLotNumber = false,
    byte[]? RowVersion = null);

/// <summary>
/// How many months of sales a category keeps in stock (Hedef ay): its own value, or the one of the nearest category above it that
/// has one. One place for the purchase suggestion, the category list and its form.
/// </summary>
public static class CategoryTargetMonths
{
    /// <summary>What counts when neither the category nor one above it has a value.</summary>
    public const int Default = 3;

    /// <summary>The smallest value a category can have: keep no stock, buy only what orders wait for.</summary>
    public const int Min = 0;

    public const int Max = 120;

    /// <summary>What the API and the form answer to a value outside the limits.</summary>
    public static readonly string RangeMessage = $"Hedef ay {Min} ile {Max} arasında olmalı.";

    /// <summary>The nearest value from the category up its parents, else <see cref="Default"/>.</summary>
    public static int Of(Guid categoryId, IReadOnlyDictionary<Guid, (Guid? ParentId, int? Own)> categories) =>
        Nearest(categoryId, categories) ?? Default;

    /// <summary>The same without the default, for a screen that says where the number comes from: null when nobody on the way up has a value.</summary>
    public static int? Nearest(Guid categoryId, IReadOnlyDictionary<Guid, (Guid? ParentId, int? Own)> categories)
    {
        // No way up is longer than the tree has categories: a circular one ends there instead of going round for ever.
        Guid? current = categoryId;
        for (var step = 0; step < categories.Count && current is { } id && categories.TryGetValue(id, out var category); step++)
        {
            if (category.Own is { } own)
            {
                return own;
            }

            current = category.ParentId;
        }

        return null;
    }
}

/// <summary>One attribute value of a base code; a number attribute uses <paramref name="NumberValue"/>, a text one <paramref name="TextValue"/>.</summary>
public sealed record AttributeValue(Guid AttributeId, decimal? NumberValue, string? TextValue);

/// <summary>
/// The belt dimensions of a base code in a belt category. <paramref name="ReferenceLengthMm"/> is in <paramref name="LengthType"/>,
/// the profile default; Li, Lw and La are the same length in each type (null where the profile's offset is missing,
/// and for timing and poly-V belts, whose length is not converted).
/// </summary>
public sealed record BeltSpecSummary(
    Guid ProfileId,
    string ProfileCode,
    BeltKind Kind,
    int ReferenceLengthMm,
    BeltLengthType? LengthType,
    int? LiMm,
    int? LwMm,
    int? LaMm,
    int? RibCount,
    int? WidthMm);

/// <summary>A base code (Ana Kod); <paramref name="Belt"/> is set for a base code of a belt category only.</summary>
public sealed record BaseCodeSummary(
    Guid Id, string Code, string CanonicalCode, Guid CategoryId, IReadOnlyList<AttributeValue> Values, BeltSpecSummary? Belt = null,
    byte[]? RowVersion = null);

/// <summary>
/// Creates or changes a base code. In a belt category the code is read as a belt (profile, length, type) and
/// <paramref name="Values"/> must be empty; elsewhere the code is normalized and the values follow the category template.
/// <paramref name="RowVersion"/> is the version the editor opened; when the base code or its values have changed since, the update is refused with 409.
/// </summary>
public sealed record SaveBaseCodeRequest(string Code, Guid CategoryId, IReadOnlyList<AttributeValue>? Values = null, byte[]? RowVersion = null);

public sealed record AltCode(string Code, AltCodeKind Kind);

/// <summary>An additional unit of a product: one of it is <paramref name="Factor"/> of the product's base unit.</summary>
public sealed record ProductUnit(Guid UnitId, decimal Factor);

/// <summary>A unit a card is counted in, by name: <paramref name="Factor"/> base units make one (1 for the base unit).</summary>
public sealed record ProductUnitInfo(Guid UnitId, string Name, decimal Factor, bool IsBase);

/// <summary>The minimum and maximum stock wanted at a location; either can be left out.</summary>
public sealed record LocationLevel(Guid BranchId, decimal? Min, decimal? Max);

/// <summary>The minimum and maximum of a card at a location, in the card's base unit, as other modules read them (T2-07).</summary>
public sealed record ProductLevel(Guid ProductId, Guid BranchId, decimal? Min, decimal? Max);

/// <summary>A stock card (Stok Kartı). <paramref name="ListPrice"/> and <paramref name="Currency"/> are null unless the viewer may see prices.
/// <paramref name="EquivalenceKey"/>, <paramref name="ParseStatus"/> and <paramref name="Affixes"/> are how the equivalence engine read its full code.</summary>
public sealed record ProductSummary(
    Guid Id,
    string InternalCode,
    Guid CategoryId,
    Guid? BaseCodeId,
    Guid BrandId,
    string Designation,
    string NormalizedDesignation,
    string Name,
    Guid UnitId,
    TrackingType TrackingType,
    Guid? PreferredSupplierId,
    decimal? ListPrice,
    string? Currency,
    string? Note,
    bool IsActive,
    IReadOnlyList<string> Barcodes,
    IReadOnlyList<AltCode> AltCodes,
    IReadOnlyList<ProductUnit> Units,
    IReadOnlyList<LocationLevel> LocationLevels,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    byte[] RowVersion,
    string? EquivalenceKey = null,
    ParseStatus ParseStatus = ParseStatus.Pending,
    IReadOnlyList<ProductAffixInfo>? Affixes = null);

/// <summary>
/// Creates or changes a stock card. The internal code is given by the system and never changes; a blank
/// <paramref name="Name"/> becomes the designation. Without the price permission the price fields are ignored.
/// The lists (barcodes, alternative codes, units, location levels) replace the old ones. On an update,
/// <paramref name="RowVersion"/> is the version the editor opened; when the card has changed since, the update is refused with 409.
/// </summary>
/// <param name="IdempotencyKey">
/// Of a new card, at most 64 characters: the same key again makes no second one but answers the card it made (200), as it stands by then.
/// Without it every request makes a card. An update and an import do not look at it.
/// </param>
public sealed record SaveProductRequest(
    Guid? CategoryId,
    Guid? BaseCodeId,
    Guid BrandId,
    string Designation,
    string? Name,
    Guid UnitId,
    TrackingType TrackingType = TrackingType.None,
    Guid? PreferredSupplierId = null,
    decimal? ListPrice = null,
    string? Currency = null,
    string? Note = null,
    bool IsActive = true,
    IReadOnlyList<string>? Barcodes = null,
    IReadOnlyList<AltCode>? AltCodes = null,
    IReadOnlyList<ProductUnit>? Units = null,
    IReadOnlyList<LocationLevel>? LocationLevels = null,
    byte[]? RowVersion = null,
    string? IdempotencyKey = null);

/// <summary>
/// What other modules need to know about a stock card; they never read the module's tables (ADR 0001).
/// <paramref name="TracksStorageCondition"/> and <paramref name="AllowsLotNumber"/> are the card's category settings (stock keeps the
/// storage condition only where it is tracked; a lot number may be written only where it is allowed, and is never required);
/// <paramref name="BaseUnitAllowsFraction"/> says whether stock quantities in the base unit may be fractional.
/// </summary>
public sealed record ProductInfo(
    Guid Id,
    string InternalCode,
    string Designation,
    string Name,
    Guid BrandId,
    Guid BaseUnitId,
    TrackingType TrackingType,
    bool IsActive,
    Guid CategoryId = default,
    bool TracksStorageCondition = false,
    bool BaseUnitAllowsFraction = false,
    bool AllowsLotNumber = false);

/// <summary>A category by its name and the one above it; null at the top.</summary>
public sealed record CategoryReference(string Name, Guid? ParentId);

/// <summary>
/// The read side other modules use. A passive card (<see cref="ProductInfo.IsActive"/> false) is still found,
/// but stock entries must refuse it.
/// </summary>
public interface IProductCatalog
{
    Task<ProductInfo?> FindAsync(Guid productId, CancellationToken cancellationToken = default);

    /// <summary>True only for a card that exists and is active.</summary>
    Task<bool> IsActiveAsync(Guid productId, CancellationToken cancellationToken = default);

    /// <summary>The cards with these ids, in one read; unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<Guid, ProductInfo>> FindManyAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    /// <summary>The cards whose internal code or normalized full code is <paramref name="code"/>, by internal code.</summary>
    Task<IReadOnlyList<ProductInfo>> FindByCodeAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many base units one <paramref name="unitId"/> of the product is: 1 for the base unit, the factor for
    /// an additional unit, null when the product does not use that unit (or does not exist).
    /// </summary>
    Task<decimal?> GetUnitFactorAsync(Guid productId, Guid unitId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The additional units of these cards with their factors, in one read (a batch of count lines); the base unit (factor
    /// 1) is not listed. Unknown cards and cards without additional units are left out.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, decimal>>> GetUnitFactorsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// The units a card is counted in (issue 11's stock forms): the base unit first (factor 1), then the additional units by
    /// factor; empty when the card does not exist.
    /// </summary>
    Task<IReadOnlyList<ProductUnitInfo>> GetUnitsAsync(Guid productId, CancellationToken cancellationToken = default);

    /// <summary>The names of these units in one read (a reservation names the base unit of each of its products); unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetUnitNamesAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken cancellationToken = default);

    /// <summary>The names of these brands in one read (a report names the brand of each line, issue 15); unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetBrandNamesAsync(IReadOnlyCollection<Guid> brandIds, CancellationToken cancellationToken = default);

    /// <summary>Every category in one read: what is said of one goes for those below it (the discounts of a customer, CRM-11).</summary>
    Task<IReadOnlyDictionary<Guid, CategoryReference>> GetCategoriesAsync(CancellationToken cancellationToken = default);

    /// <summary>The names of these equivalence groups in one read (the sales by equivalent group, T2-11); unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetEquivalenceGroupNamesAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// The min and max of every card at these locations (T2-07), in no order; those of passive cards too. With a
    /// <paramref name="text"/> (at least two characters, which the caller checks) only the cards whose internal code or
    /// normalized full code contains it.
    /// </summary>
    Task<IReadOnlyList<ProductLevel>> ListLocationLevelsAsync(IReadOnlyCollection<Guid> branchIds, string? text, CancellationToken cancellationToken = default);
}

/// <summary>
/// A belt profile (Kayış Profili). <paramref name="EffectiveOffsetMm"/> is Lw − Li and <paramref name="OuterOffsetMm"/> is La − Li;
/// timing and poly-V profiles have neither and no <paramref name="DefaultLengthType"/>. <paramref name="EquivalentProfileIds"/> are
/// the conditionally equivalent profiles (B≈BX), kept as data only. <paramref name="IsUsed"/> is true once a base code
/// uses the profile: then its code, kind, default length type and offsets are fixed and it can only be made passive.
/// </summary>
public sealed record BeltProfileSummary(
    Guid Id,
    string Code,
    string CanonicalCode,
    BeltKind Kind,
    BeltStructure? Structure,
    decimal? TopWidthMm,
    decimal? HeightMm,
    BeltLengthType? DefaultLengthType,
    decimal? EffectiveOffsetMm,
    decimal? OuterOffsetMm,
    bool IsActive,
    string? Note,
    IReadOnlyList<Guid> EquivalentProfileIds,
    bool IsUsed,
    byte[] RowVersion);

/// <summary>
/// Creates or changes a belt profile. The equivalent profiles replace the old ones (the pairing is symmetric).
/// On an update, <paramref name="RowVersion"/> is the version the editor opened; when the profile has changed since, the update is refused with 409.
/// </summary>
public sealed record SaveBeltProfileRequest(
    string Code,
    BeltKind Kind,
    BeltStructure? Structure = null,
    decimal? TopWidthMm = null,
    decimal? HeightMm = null,
    BeltLengthType? DefaultLengthType = null,
    decimal? EffectiveOffsetMm = null,
    decimal? OuterOffsetMm = null,
    bool IsActive = true,
    string? Note = null,
    IReadOnlyList<Guid>? EquivalentProfileIds = null,
    byte[]? RowVersion = null);

/// <summary>The standard profiles that were missing and have been added; the ones already there are left as they are.</summary>
public sealed record LoadDefaultBeltProfilesResult(IReadOnlyList<string> AddedCodes);

/// <summary>What a belt text was read as.</summary>
public enum BeltParseKind
{
    /// <summary>A belt base code.</summary>
    Code = 1,

    /// <summary>Top width × length, such as 17x1350: a search, not a code.</summary>
    SizeQuery = 2,

    /// <summary>A profile with a short number, such as B53: entered as an alternative code (inch designation).</summary>
    InchDesignation = 3,

    Unrecognized = 4,
}

/// <summary>
/// How a belt text reads, for the live preview of the base-code screen. For a code: the profile, the length and type
/// as written (<paramref name="LengthTypeExplicit"/> false when the profile default was taken), the reference length
/// in the profile default type, the same length in Li, Lw and La, and the canonical code. For a size query: its top
/// width and length. <paramref name="Message"/> says in Turkish why the text is not a base code (or that its profile is passive).
/// </summary>
public sealed record BeltCodePreview(
    BeltParseKind Kind,
    string? CanonicalCode = null,
    Guid? ProfileId = null,
    string? ProfileCode = null,
    BeltKind? BeltKind = null,
    bool ProfileIsActive = true,
    int? LengthMm = null,
    BeltLengthType? LengthType = null,
    bool LengthTypeExplicit = false,
    int? ReferenceLengthMm = null,
    BeltLengthType? ReferenceLengthType = null,
    int? LiMm = null,
    int? LwMm = null,
    int? LaMm = null,
    int? RibCount = null,
    int? WidthMm = null,
    decimal? SizeTopWidthMm = null,
    int? SizeLengthMm = null,
    string? Message = null);
