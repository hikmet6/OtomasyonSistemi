using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// One way a typed belt code reads: the length taken as <see cref="LengthType"/> and converted to the profile's default
/// type (<see cref="ReferenceLengthMm"/>, <see cref="CanonicalCode"/>). <see cref="Label"/> (<c>Lw 1350</c>) is set only
/// when the code reads more than one way.
/// </summary>
internal sealed record BeltReading(string? Label, BeltLengthType? LengthType, int ReferenceLengthMm, string CanonicalCode);

/// <summary>
/// The readings of a typed belt code (issue 08). A length written with its type reads one way. Without a type, the
/// profile's default type comes first, then each other type the profile's offsets convert to a different reference
/// length (<c>B 1350</c>: Li 1350, then Lw 1350 = B1310LI, La 1350 = B1281LI). Pure.
/// </summary>
internal static class BeltReadings
{
    private static readonly BeltLengthType[] Types = [BeltLengthType.Li, BeltLengthType.Lw, BeltLengthType.La];

    public static IReadOnlyList<BeltReading> For(ParsedBeltCode code)
    {
        var written = new BeltReading(null, code.LengthType, code.ReferenceLengthMm, code.CanonicalCode);
        if (code.LengthTypeExplicit || code.Profile.DefaultLengthType is not { } reference || code.RibCount is not null || code.WidthMm is not null)
        {
            return [written];
        }

        var readings = new List<BeltReading> { written with { Label = Label(reference, code.LengthMm) } };
        foreach (var type in Types.Where(t => t != reference))
        {
            if (BeltLength.ToReference(code.LengthMm, type, code.Profile) is { } length
                && readings.All(r => r.ReferenceLengthMm != length))
            {
                readings.Add(new BeltReading(Label(type, code.LengthMm), type, length, BeltCodeFormatter.Format(code.Profile, length)));
            }
        }

        return readings.Count == 1 ? [written] : readings;
    }

    private static string Label(BeltLengthType type, int lengthMm) =>
        string.Create(CultureInfo.InvariantCulture, $"{type} {lengthMm}");
}
