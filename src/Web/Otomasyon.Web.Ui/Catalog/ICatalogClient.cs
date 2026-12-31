using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Catalog;

/// <summary>
/// The Catalog module's API as the screens use it. The web client implements it over HTTP; the future
/// desktop app supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface ICatalogClient
{
    Task<ApiResult<IReadOnlyList<UnitSummary>>> GetUnitsAsync();

    Task<ApiResult<UnitSummary>> CreateUnitAsync(SaveUnitRequest request);

    Task<ApiResult<UnitSummary>> UpdateUnitAsync(Guid id, SaveUnitRequest request);

    Task<ApiResult<IReadOnlyList<BrandSummary>>> GetBrandsAsync();

    Task<ApiResult<BrandSummary>> CreateBrandAsync(SaveBrandRequest request);

    Task<ApiResult<BrandSummary>> UpdateBrandAsync(Guid id, SaveBrandRequest request);

    Task<ApiResult<IReadOnlyList<CategorySummary>>> GetCategoriesAsync();

    Task<ApiResult<CategorySummary>> CreateCategoryAsync(SaveCategoryRequest request);

    Task<ApiResult<CategorySummary>> UpdateCategoryAsync(Guid id, SaveCategoryRequest request);

    /// <summary>Base codes by code text, category and the range of one number attribute; every filter is optional.</summary>
    Task<ApiResult<IReadOnlyList<BaseCodeSummary>>> SearchBaseCodesAsync(
        string? query = null, Guid? categoryId = null, Guid? attributeId = null, decimal? min = null, decimal? max = null);

    Task<ApiResult<BaseCodeSummary>> GetBaseCodeAsync(Guid id);

    Task<ApiResult<BaseCodeSummary>> CreateBaseCodeAsync(SaveBaseCodeRequest request);

    Task<ApiResult<BaseCodeSummary>> UpdateBaseCodeAsync(Guid id, SaveBaseCodeRequest request);

    /// <summary>Every belt profile, passive ones included.</summary>
    Task<ApiResult<IReadOnlyList<BeltProfileSummary>>> GetBeltProfilesAsync();

    Task<ApiResult<BeltProfileSummary>> CreateBeltProfileAsync(SaveBeltProfileRequest request);

    Task<ApiResult<BeltProfileSummary>> UpdateBeltProfileAsync(Guid id, SaveBeltProfileRequest request);

    /// <summary>Deletes a profile no base code uses; a used one is refused (make it passive instead).</summary>
    Task<ApiResult> DeleteBeltProfileAsync(Guid id);

    /// <summary>Adds the standard profiles that are missing; the ones already there are left as they are.</summary>
    Task<ApiResult<LoadDefaultBeltProfilesResult>> LoadDefaultBeltProfilesAsync();

    /// <summary>How a belt text reads (the live preview); nothing is saved.</summary>
    Task<ApiResult<BeltCodePreview>> ParseBeltCodeAsync(string text);

    /// <summary>Stock cards, passive ones included; every filter is optional.</summary>
    Task<ApiResult<IReadOnlyList<ProductSummary>>> SearchProductsAsync(
        string? query = null, Guid? categoryId = null, Guid? brandId = null, ParseStatus? parseStatus = null);

    Task<ApiResult<ProductSummary>> CreateProductAsync(SaveProductRequest request);

    Task<ApiResult<ProductSummary>> UpdateProductAsync(Guid id, SaveProductRequest request);
}

/// <summary>Turkish names for the catalog enums.</summary>
public static class CatalogNames
{
    /// <summary>The culture numbers are typed and shown in: the decimal separator is a comma (125,50). A decimal box is a <c>NumberBox</c>, which has it already.</summary>
    public static readonly System.Globalization.CultureInfo Culture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// The tracking a card may be given in T1 (issue 10, owner ruling S3): none. A lot number comes from the category
    /// ("Lot numarası yazılabilir"), and serial tracking waits for a later release; a card that already has one keeps it on screen.
    /// </summary>
    public static IReadOnlyList<TrackingType> TrackingChoices(TrackingType current) =>
        current == TrackingType.None ? [TrackingType.None] : [TrackingType.None, current];

    public static readonly IReadOnlyList<EquivalenceMode> EquivalenceModes = [EquivalenceMode.Automatic, EquivalenceMode.Manual];

    public static readonly IReadOnlyList<AttributeValueType> ValueTypes = [AttributeValueType.Number, AttributeValueType.Text];

    public static readonly IReadOnlyList<AttributeSizeRole> SizeRoles =
        [AttributeSizeRole.None, AttributeSizeRole.Bore, AttributeSizeRole.Outer, AttributeSizeRole.Width];

    public static string Of(AttributeSizeRole role) => role switch
    {
        AttributeSizeRole.Bore => "İç çap (d)",
        AttributeSizeRole.Outer => "Dış çap (D)",
        AttributeSizeRole.Width => "Genişlik (B)",
        _ => "Yok",
    };

    public static readonly IReadOnlyList<AltCodeKind> AltCodeKinds =
        [AltCodeKind.Oem, AltCodeKind.Old, AltCodeKind.Supplier, AltCodeKind.Inch, AltCodeKind.Other];

    public static readonly IReadOnlyList<CodeScheme> CodeSchemes = [CodeScheme.Standard, CodeScheme.Belt];

    public static readonly IReadOnlyList<BeltKind> BeltKinds = [BeltKind.Classic, BeltKind.Narrow, BeltKind.Timing, BeltKind.PolyV];

    public static readonly IReadOnlyList<BeltStructure> BeltStructures = [BeltStructure.Plain, BeltStructure.Cogged];

    public static readonly IReadOnlyList<BeltLengthType> BeltLengthTypes = [BeltLengthType.Li, BeltLengthType.Lw, BeltLengthType.La];

    public static string Of(CodeScheme scheme) => scheme switch
    {
        CodeScheme.Standard => "Standart",
        CodeScheme.Belt => "Kayış",
        _ => string.Empty,
    };

    public static string Of(BeltKind kind) => kind switch
    {
        BeltKind.Classic => "Klasik",
        BeltKind.Narrow => "Dar",
        BeltKind.Timing => "Triger",
        BeltKind.PolyV => "Poly-V",
        _ => string.Empty,
    };

    public static string Of(BeltStructure? structure) => structure switch
    {
        BeltStructure.Plain => "Düz",
        BeltStructure.Cogged => "Dişli",
        _ => string.Empty,
    };

    /// <summary>The length type as written in codes (Li, Lw, La); none for timing (pitch length) and poly-V profiles.</summary>
    public static string Of(BeltLengthType? type) => type?.ToString() ?? string.Empty;

    public static string Of(TrackingType type) => type switch
    {
        TrackingType.None => "Yok",
        TrackingType.Lot => "Lot",
        TrackingType.Serial => "Seri",
        _ => string.Empty,
    };

    public static string Of(EquivalenceMode mode) => mode switch
    {
        EquivalenceMode.Automatic => "Otomatik",
        EquivalenceMode.Manual => "Elle",
        _ => string.Empty,
    };

    public static string Of(AttributeValueType type) => type switch
    {
        AttributeValueType.Number => "Sayı",
        AttributeValueType.Text => "Metin",
        _ => string.Empty,
    };

    public static string Of(AltCodeKind kind) => kind switch
    {
        AltCodeKind.Oem => "OEM",
        AltCodeKind.Old => "Eski kod",
        AltCodeKind.Supplier => "Tedarikçi kodu",
        AltCodeKind.Inch => "İnç gösterimi",
        AltCodeKind.Other => "Diğer",
        _ => string.Empty,
    };

    /// <summary>The categories as <see cref="CategoryTargetMonths"/> reads them.</summary>
    public static IReadOnlyDictionary<Guid, (Guid? ParentId, int? Own)> TargetsOf(IReadOnlyList<CategorySummary> categories) =>
        categories.ToDictionary(c => c.Id, c => (c.ParentId, c.TargetMonths));

    /// <summary>The target months of a category, saying where the number comes from when it is not its own.</summary>
    public static string TargetMonths(CategorySummary category, IReadOnlyDictionary<Guid, (Guid? ParentId, int? Own)> targets) =>
        category.TargetMonths is { } own ? $"{own}"
        : CategoryTargetMonths.Nearest(category.Id, targets) is { } inherited ? $"{inherited} (devralınan)"
        : $"{CategoryTargetMonths.Default} (varsayılan)";

    /// <summary>The categories in tree order (parents before their children, siblings by name) with their depth.</summary>
    public static IReadOnlyList<(CategorySummary Category, int Depth)> InTreeOrder(IReadOnlyList<CategorySummary> categories)
    {
        var ids = categories.Select(c => c.Id).ToHashSet();
        var ordered = new List<(CategorySummary, int)>();

        void Add(CategorySummary category, int depth)
        {
            ordered.Add((category, depth));
            foreach (var child in categories.Where(c => c.ParentId == category.Id).OrderBy(c => c.Name, StringComparer.CurrentCulture))
            {
                Add(child, depth + 1);
            }
        }

        foreach (var root in categories.Where(c => c.ParentId is null || !ids.Contains(c.ParentId.Value)).OrderBy(c => c.Name, StringComparer.CurrentCulture))
        {
            Add(root, 0);
        }

        return ordered;
    }
}
