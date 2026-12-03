using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Tests;

/// <summary>
/// A fixed profile table for the belt unit tests. The Li/Lw/La offsets are test values, not the real ones:
/// the owner enters those.
/// </summary>
internal static class BeltTestProfiles
{
    public static readonly BeltProfileInfo B = V("B", BeltKind.Classic, BeltStructure.Plain, 17, BeltLengthType.Li, effective: 40, outer: 69);
    public static readonly BeltProfileInfo BX = V("BX", BeltKind.Classic, BeltStructure.Cogged, 17, BeltLengthType.Li);
    public static readonly BeltProfileInfo SPB = V("SPB", BeltKind.Narrow, BeltStructure.Plain, 16.3m, BeltLengthType.Lw);
    public static readonly BeltProfileInfo XPB = V("XPB", BeltKind.Narrow, BeltStructure.Cogged, 16.3m, BeltLengthType.Lw);
    public static readonly BeltProfileInfo SPC = V("SPC", BeltKind.Narrow, BeltStructure.Plain, 22, BeltLengthType.Lw, effective: 56, outer: 94);
    public static readonly BeltProfileInfo SPA = V("SPA", BeltKind.Narrow, BeltStructure.Plain, 12.7m, BeltLengthType.Lw, effective: 45.5m);

    /// <summary>Not a real profile: it is here so that XPB has to win over a shorter code it ends with.</summary>
    public static readonly BeltProfileInfo PB = V("PB", BeltKind.Classic, BeltStructure.Plain, 15, BeltLengthType.Li);

    /// <summary>
    /// Synthetic: real 3V/5V/8V lengths are written in tenths of an inch, so these two stand only for profile codes
    /// that start with a digit (and are not in the standard list).
    /// </summary>
    public static readonly BeltProfileInfo V3 = V("3V", BeltKind.Narrow, BeltStructure.Plain, 9.5m, BeltLengthType.La);
    public static readonly BeltProfileInfo V5 = V("5V", BeltKind.Narrow, BeltStructure.Plain, 16, BeltLengthType.La);
    public static readonly BeltProfileInfo M8 = Other("8M", BeltKind.Timing);
    public static readonly BeltProfileInfo M14 = Other("14M", BeltKind.Timing);
    public static readonly BeltProfileInfo T5 = Other("T5", BeltKind.Timing);
    public static readonly BeltProfileInfo AT5 = Other("AT5", BeltKind.Timing);
    public static readonly BeltProfileInfo PK = Other("PK", BeltKind.PolyV);
    public static readonly BeltProfileInfo PJ = Other("PJ", BeltKind.PolyV);

    public static readonly IReadOnlyList<BeltProfileInfo> All = [B, BX, SPB, XPB, SPC, SPA, PB, V3, V5, M8, M14, T5, AT5, PK, PJ];

    public static BeltProfileInfo V(
        string code, BeltKind kind, BeltStructure structure, decimal topWidth, BeltLengthType defaultType,
        decimal? effective = null, decimal? outer = null, bool isActive = true) =>
        new(Guid.NewGuid(), code, code, kind, structure, topWidth, defaultType, effective, outer, isActive);

    private static BeltProfileInfo Other(string code, BeltKind kind) =>
        new(Guid.NewGuid(), code, code, kind, null, null, null, null, null, true);
}
