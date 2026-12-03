using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// What the belt parser needs to know about a belt profile (Kayış Profili). <paramref name="EffectiveOffsetMm"/> is
/// Lw − Li and <paramref name="OuterOffsetMm"/> is La − Li; either is null until the owner enters it.
/// Timing and poly-V profiles have no <paramref name="DefaultLengthType"/>: their length is never converted.
/// </summary>
internal sealed record BeltProfileInfo(
    Guid Id,
    string Code,
    string CanonicalCode,
    BeltKind Kind,
    BeltStructure? Structure,
    decimal? TopWidthMm,
    BeltLengthType? DefaultLengthType,
    decimal? EffectiveOffsetMm,
    decimal? OuterOffsetMm,
    bool IsActive);

/// <summary>What a belt text turned out to be: a belt code, a size query, an inch designation, or nothing readable.</summary>
internal abstract record BeltParseResult;

/// <summary>
/// A belt base code. <paramref name="LengthMm"/> and <paramref name="LengthType"/> are as written (the type is the
/// profile default when <paramref name="LengthTypeExplicit"/> is false); <paramref name="ReferenceLengthMm"/> is the
/// length in the profile default type, which the canonical code carries.
/// </summary>
internal sealed record ParsedBeltCode(
    BeltProfileInfo Profile,
    int LengthMm,
    BeltLengthType? LengthType,
    bool LengthTypeExplicit,
    int ReferenceLengthMm,
    int? RibCount,
    int? WidthMm,
    string CanonicalCode) : BeltParseResult;

/// <summary>A size query such as <c>17x1350</c>: every belt whose profile has this top width and whose reference length is this.</summary>
internal sealed record BeltSizeQuery(decimal TopWidthMm, int LengthMm) : BeltParseResult;

/// <summary>A profile with a short number such as <c>B53</c>: an inch designation, entered as an alternative code, never as a base code.</summary>
internal sealed record InchDesignation(BeltProfileInfo Profile, string Text) : BeltParseResult;

/// <summary>Text that is not a belt code, with the reason in Turkish.</summary>
internal sealed record UnrecognizedBeltCode(string Reason) : BeltParseResult;

/// <summary>A belt length in all three length types; a type whose offset is missing is null.</summary>
internal sealed record BeltLengths(int? LiMm, int? LwMm, int? LaMm);
