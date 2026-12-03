using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// Writes the canonical code of a belt from its parts, with the profile's canonical code and no culture-dependent
/// separators: V belts profile + reference length + default type (<c>SPC5300LW</c>), poly-V rib count + profile +
/// length (<c>6PK1200</c>), timing length + profile + width (<c>12008M30</c>).
/// </summary>
internal static class BeltCodeFormatter
{
    public static string Format(BeltProfileInfo profile, int referenceLengthMm, int? ribCount = null, int? widthMm = null) =>
        profile.Kind switch
        {
            BeltKind.PolyV => string.Create(CultureInfo.InvariantCulture, $"{ribCount}{profile.CanonicalCode}{referenceLengthMm}"),
            BeltKind.Timing => string.Create(CultureInfo.InvariantCulture, $"{referenceLengthMm}{profile.CanonicalCode}{widthMm}"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{profile.CanonicalCode}{referenceLengthMm}{BeltLength.Suffix(profile.DefaultLengthType)}"),
        };
}
