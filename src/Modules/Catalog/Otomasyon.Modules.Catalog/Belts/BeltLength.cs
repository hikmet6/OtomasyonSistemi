using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// Converts a V belt length between its length types with the profile's offsets (Li is the zero point:
/// Lw = Li + effective offset, La = Li + outer offset). Results are rounded to the millimetre, halves away from zero.
/// </summary>
internal static class BeltLength
{
    /// <summary>
    /// The length in the profile's default type, or null when the profile has no default type (timing, poly-V)
    /// or an offset the conversion needs has not been entered.
    /// </summary>
    public static int? ToReference(decimal length, BeltLengthType from, BeltProfileInfo profile)
    {
        if (profile.DefaultLengthType is not { } reference)
        {
            return null;
        }

        if (from == reference)
        {
            return Round(length);
        }

        return Offset(from, profile) is { } fromOffset && Offset(reference, profile) is { } referenceOffset
            ? Round(length - fromOffset + referenceOffset)
            : null;
    }

    /// <summary>A reference length in Li, Lw and La; types the offsets do not reach, and every type of a profile without a default type, are null.</summary>
    public static BeltLengths AllTypes(int referenceLengthMm, BeltProfileInfo profile)
    {
        if (profile.DefaultLengthType is not { } reference)
        {
            return new BeltLengths(null, null, null);
        }

        var referenceOffset = Offset(reference, profile);

        int? In(BeltLengthType type) =>
            type == reference ? referenceLengthMm
            : referenceOffset is { } from && Offset(type, profile) is { } to ? Round(referenceLengthMm - from + to)
            : null;

        return new BeltLengths(In(BeltLengthType.Li), In(BeltLengthType.Lw), In(BeltLengthType.La));
    }

    /// <summary>The upper-case suffix a canonical code carries for a length type.</summary>
    public static string Suffix(BeltLengthType? type) => type switch
    {
        BeltLengthType.Li => "LI",
        BeltLengthType.Lw => "LW",
        BeltLengthType.La => "LA",
        _ => string.Empty,
    };

    private static decimal? Offset(BeltLengthType type, BeltProfileInfo profile) => type switch
    {
        BeltLengthType.Li => 0m,
        BeltLengthType.Lw => profile.EffectiveOffsetMm,
        BeltLengthType.La => profile.OuterOffsetMm,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private static int Round(decimal length) =>
        (int)Math.Round(length, 0, MidpointRounding.AwayFromZero);
}
