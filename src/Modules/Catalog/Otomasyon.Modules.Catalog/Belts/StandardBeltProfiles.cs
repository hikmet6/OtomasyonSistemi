using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// The standard profiles the owner chose (2026-12-03) with their ISO top widths and heights. Timing and poly-V
/// profiles carry no dimensions: their width is that of the belt, not the profile. No Li/Lw/La offset is written here.
/// </summary>
internal static class StandardBeltProfiles
{
    public sealed record Standard(string Code, BeltKind Kind, BeltStructure? Structure, decimal? TopWidthMm, decimal? HeightMm, BeltLengthType? DefaultLengthType);

    public static readonly IReadOnlyList<Standard> All =
    [
        Classic("A", BeltStructure.Plain, 13, 8),
        Classic("B", BeltStructure.Plain, 17, 11),
        Classic("C", BeltStructure.Plain, 22, 14),
        Classic("Z", BeltStructure.Plain, 10, 6),
        Narrow("SPZ", BeltStructure.Plain, 9.7m, 8),
        Narrow("SPA", BeltStructure.Plain, 12.7m, 10),
        Narrow("SPB", BeltStructure.Plain, 16.3m, 13),
        Narrow("SPC", BeltStructure.Plain, 22, 18),
        Narrow("XPZ", BeltStructure.Cogged, 9.7m, 8),
        Narrow("XPA", BeltStructure.Cogged, 12.7m, 10),
        Narrow("XPB", BeltStructure.Cogged, 16.3m, 13),
        Narrow("XPC", BeltStructure.Cogged, 22, 18),
        Classic("AX", BeltStructure.Cogged, 13, 8),
        Classic("BX", BeltStructure.Cogged, 17, 11),
        Classic("CX", BeltStructure.Cogged, 22, 14),
        Other("3M", BeltKind.Timing),
        Other("5M", BeltKind.Timing),
        Other("8M", BeltKind.Timing),
        Other("14M", BeltKind.Timing),
        Other("T5", BeltKind.Timing),
        Other("T10", BeltKind.Timing),
        Other("AT5", BeltKind.Timing),
        Other("AT10", BeltKind.Timing),
        Other("GT2", BeltKind.Timing),
        Other("PJ", BeltKind.PolyV),
        Other("PK", BeltKind.PolyV),
        Other("PL", BeltKind.PolyV),
    ];

    /// <summary>The conditionally equivalent pairs the owner named: a cogged profile can stand in for the plain one of the same size.</summary>
    public static readonly IReadOnlyList<(string, string)> Pairs = [("B", "BX"), ("SPB", "XPB")];

    private static Standard Classic(string code, BeltStructure structure, decimal width, decimal height) =>
        new(code, BeltKind.Classic, structure, width, height, BeltLengthType.Li);

    private static Standard Narrow(string code, BeltStructure structure, decimal width, decimal height) =>
        new(code, BeltKind.Narrow, structure, width, height, BeltLengthType.Lw);

    private static Standard Other(string code, BeltKind kind) => new(code, kind, null, null, null, null);
}
