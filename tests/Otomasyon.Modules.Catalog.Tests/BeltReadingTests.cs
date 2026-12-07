using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Tests;

/// <summary>
/// A V belt code typed without a length type also reads as the other types converted to the default one, each a group
/// of its own with the type as its label (issue 08).
/// </summary>
public sealed class BeltReadingTests
{
    private static ParsedBeltCode Parse(string text) => Assert.IsType<ParsedBeltCode>(BeltCodeParser.Parse(text, BeltTestProfiles.All));

    [Fact]
    public void Without_a_type_the_default_type_comes_first_then_the_others_labelled()
    {
        var readings = BeltReadings.For(Parse("B 1350"));

        Assert.Equal(
            [("Li 1350", "B1350LI"), ("Lw 1350", "B1310LI"), ("La 1350", "B1281LI")],
            readings.Select(r => (r.Label, r.CanonicalCode)));
        Assert.Equal([BeltLengthType.Li, BeltLengthType.Lw, BeltLengthType.La], readings.Select(r => r.LengthType));
    }

    [Fact]
    public void A_written_type_gives_one_unlabelled_reading()
    {
        var reading = Assert.Single(BeltReadings.For(Parse("B 1350 Li")));

        Assert.Equal((null, "B1350LI"), (reading.Label, reading.CanonicalCode));
    }

    [Fact]
    public void A_type_whose_offset_is_missing_gives_no_reading()
    {
        // SPA has an effective offset only: La cannot be converted.
        var readings = BeltReadings.For(Parse("SPA 1250"));

        Assert.Equal(["Lw 1250", "Li 1250"], readings.Select(r => r.Label));
    }

    [Fact]
    public void A_profile_without_offsets_gives_one_unlabelled_reading()
    {
        var reading = Assert.Single(BeltReadings.For(Parse("BX 1350")));

        Assert.Equal((null, "BX1350LI"), (reading.Label, reading.CanonicalCode));
    }

    [Fact]
    public void A_belt_without_length_types_gives_one_reading()
    {
        var reading = Assert.Single(BeltReadings.For(Parse("6PK1200")));

        Assert.Null(reading.Label);
        Assert.Equal(Parse("6PK1200").CanonicalCode, reading.CanonicalCode);
    }
}
