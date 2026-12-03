using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// Converts a V belt length between its length types with the profile's offsets (Li is the zero point:
/// Lw = Li + effective offset, La = Li + outer offset). The offset difference between two types is rounded once to
/// the millimetre, halves away from zero, and added to the whole-millimetre length:
/// <c>to = round(length) + round(offset(to) − offset(from))</c>. Because rounding away from zero is symmetric, a
/// length shown in any type (<see cref="AllTypes"/>) reads back (<see cref="ToReference"/>) to the same reference length.
/// </summary>
internal static class BeltLength
{
    /// <summary>
    /// The length in the profile's default type, or null when the profile has no default type (timing, poly-V)
    /// or an offset the conversion needs has not been entered.
    /// </summary>
    public static int? ToReference(decimal length, BeltLengthType from, BeltProfileInfo profile) =>
        profile.DefaultLengthType is { } reference && Shift(from, reference, profile) is { } shift
            ? Round(length) + shift
            : null;

    /// <summary>A reference length in Li, Lw and La; types the offsets do not reach, and every type of a profile without a default type, are null.</summary>
    public static BeltLengths AllTypes(int referenceLengthMm, BeltProfileInfo profile)
    {
        if (profile.DefaultLengthType is not { } reference)
        {
            return new BeltLengths(null, null, null);
        }

        int? In(BeltLengthType type) => Shift(reference, type, profile) is { } shift ? referenceLengthMm + shift : null;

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

    /// <summary>The whole millimetres to add to go from one type to another; zero for the same type, null when an offset is missing.</summary>
    private static int? Shift(BeltLengthType from, BeltLengthType to, BeltProfileInfo profile)
    {
        if (from == to)
        {
            return 0;
        }

        return Offset(from, profile) is { } fromOffset && Offset(to, profile) is { } toOffset
            ? Round(toOffset - fromOffset)
            : null;
    }

    private static decimal? Offset(BeltLengthType type, BeltProfileInfo profile) => type switch
    {
        BeltLengthType.Li => 0m,
        BeltLengthType.Lw => profile.EffectiveOffsetMm,
        BeltLengthType.La => profile.OuterOffsetMm,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private static int Round(decimal value) =>
        (int)Math.Round(value, 0, MidpointRounding.AwayFromZero);
}
