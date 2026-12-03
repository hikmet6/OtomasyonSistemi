using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using static Otomasyon.Modules.Catalog.Tests.BeltTestProfiles;

namespace Otomasyon.Modules.Catalog.Tests;

public sealed class BeltLengthTests
{
    [Theory]
    [InlineData(1350, BeltLengthType.Li, 1350)]
    [InlineData(1390, BeltLengthType.Lw, 1350)]
    [InlineData(1419, BeltLengthType.La, 1350)]
    public void A_classic_belt_length_is_turned_into_its_inside_length(int length, BeltLengthType from, int expected) =>
        Assert.Equal(expected, BeltLength.ToReference(length, from, B));

    [Theory]
    [InlineData(5244, BeltLengthType.Li, 5300)]
    [InlineData(5300, BeltLengthType.Lw, 5300)]
    [InlineData(5338, BeltLengthType.La, 5300)]
    public void A_narrow_belt_length_is_turned_into_its_effective_length(int length, BeltLengthType from, int expected) =>
        Assert.Equal(expected, BeltLength.ToReference(length, from, SPC));

    [Fact]
    public void The_reference_type_itself_needs_no_offset() =>
        Assert.Equal(1350, BeltLength.ToReference(1350, BeltLengthType.Lw, SPB));

    [Theory]
    [InlineData(BeltLengthType.Li)]
    [InlineData(BeltLengthType.La)]
    public void A_missing_offset_gives_no_length(BeltLengthType from) =>
        Assert.Null(BeltLength.ToReference(1350, from, SPB));

    [Fact]
    public void An_outside_length_needs_the_outer_offset_even_when_the_effective_one_is_there() =>
        Assert.Null(BeltLength.ToReference(1000, BeltLengthType.La, SPA));

    [Fact]
    public void The_offset_difference_is_rounded_once_halves_away_from_zero()
    {
        var half = V("HX", BeltKind.Classic, BeltStructure.Plain, 10, BeltLengthType.Li, effective: 0.5m, outer: 1.5m);

        Assert.Equal(1046, BeltLength.ToReference(1000, BeltLengthType.Li, SPA)); // + round(45.5) = + 46
        Assert.Equal(999, BeltLength.ToReference(1000, BeltLengthType.Lw, half)); // + round(-0.5) = - 1
        Assert.Equal(999, BeltLength.ToReference(1001, BeltLengthType.La, half)); // + round(-1.5) = - 2
        Assert.Equal(1000, BeltLength.ToReference(1000.4m, BeltLengthType.Li, half));
    }

    public static TheoryData<string, BeltLengthType> RoundTripCases()
    {
        var data = new TheoryData<string, BeltLengthType>();
        foreach (var profile in new[] { "B", "SPC", "SPA", "HALF", "B405" })
        {
            foreach (var type in new[] { BeltLengthType.Li, BeltLengthType.Lw, BeltLengthType.La })
            {
                data.Add(profile, type);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void A_length_shown_in_any_type_reads_back_to_the_same_reference_length(string profileName, BeltLengthType type)
    {
        var profile = profileName switch
        {
            "B" => B,
            "SPC" => SPC,
            "SPA" => SPA with { OuterOffsetMm = 70.5m },
            "HALF" => V("HALF", BeltKind.Classic, BeltStructure.Plain, 10, BeltLengthType.Li, effective: 0.5m, outer: 1.5m),
            _ => V("B405", BeltKind.Classic, BeltStructure.Plain, 17, BeltLengthType.Li, effective: 40.5m, outer: 69.5m),
        };

        for (var reference = 250; reference <= 3000; reference += 7)
        {
            var shown = Shown(BeltLength.AllTypes(reference, profile), type);

            Assert.NotNull(shown);
            Assert.Equal(reference, BeltLength.ToReference(shown.Value, type, profile));
        }
    }

    [Fact]
    public void A_half_millimetre_offset_does_not_drift_between_preview_and_entry()
    {
        var b405 = V("B405", BeltKind.Classic, BeltStructure.Plain, 17, BeltLengthType.Li, effective: 40.5m, outer: 69.5m);

        var reference = BeltLength.ToReference(1390, BeltLengthType.Lw, b405)!.Value;

        Assert.Equal(1349, reference); // 1390 + round(-40.5)
        Assert.Equal(1390, BeltLength.AllTypes(reference, b405).LwMm);
    }

    private static int? Shown(BeltLengths lengths, BeltLengthType type) => type switch
    {
        BeltLengthType.Li => lengths.LiMm,
        BeltLengthType.Lw => lengths.LwMm,
        _ => lengths.LaMm,
    };

    [Fact]
    public void A_timing_or_poly_v_length_has_no_type_to_turn_into()
    {
        Assert.Null(BeltLength.ToReference(1200, BeltLengthType.Li, M8));
        Assert.Equal(new BeltLengths(null, null, null), BeltLength.AllTypes(1200, PK));
    }

    [Fact]
    public void All_types_of_a_classic_belt_come_from_its_inside_length() =>
        Assert.Equal(new BeltLengths(1350, 1390, 1419), BeltLength.AllTypes(1350, B));

    [Fact]
    public void All_types_of_a_narrow_belt_come_from_its_effective_length() =>
        Assert.Equal(new BeltLengths(5244, 5300, 5338), BeltLength.AllTypes(5300, SPC));

    [Fact]
    public void Types_whose_offset_is_missing_stay_empty()
    {
        Assert.Equal(new BeltLengths(null, 1350, null), BeltLength.AllTypes(1350, SPB));
        Assert.Equal(new BeltLengths(954, 1000, null), BeltLength.AllTypes(1000, SPA)); // 1000 + round(-45.5)
    }
}
