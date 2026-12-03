using System.Globalization;
using Otomasyon.Modules.Catalog.Belts;
using static Otomasyon.Modules.Catalog.Tests.BeltTestProfiles;

namespace Otomasyon.Modules.Catalog.Tests;

public sealed class BeltCodeFormatterTests
{
    [Fact]
    public void A_v_belt_is_profile_length_and_the_profile_default_type()
    {
        Assert.Equal("SPC5300LW", BeltCodeFormatter.Format(SPC, 5300));
        Assert.Equal("B1350LI", BeltCodeFormatter.Format(B, 1350));
        Assert.Equal("3V1250LA", BeltCodeFormatter.Format(V3, 1250));
    }

    [Fact]
    public void A_poly_v_belt_is_rib_count_profile_and_length() =>
        Assert.Equal("6PK1200", BeltCodeFormatter.Format(PK, 1200, ribCount: 6));

    [Fact]
    public void A_timing_belt_is_length_profile_and_width() =>
        Assert.Equal("12008M30", BeltCodeFormatter.Format(M8, 1200, widthMm: 30));

    [Fact]
    public void The_canonical_code_uses_the_canonical_profile_code()
    {
        var written = B with { Code = "b" };

        Assert.Equal("B1350LI", BeltCodeFormatter.Format(written, 1350));
    }

    [Fact]
    public void Numbers_are_written_without_culture_separators()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            Assert.Equal("SPC12500LW", BeltCodeFormatter.Format(SPC, 12500));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData("SPC 5300 Lw")]
    [InlineData("B 1419 La")]
    [InlineData("6 PK 1200")]
    [InlineData("1200-8M-30")]
    public void A_canonical_code_parses_back_to_itself(string text)
    {
        var canonical = Assert.IsType<ParsedBeltCode>(BeltCodeParser.Parse(text, All), exactMatch: true).CanonicalCode;

        Assert.Equal(canonical, Assert.IsType<ParsedBeltCode>(BeltCodeParser.Parse(canonical, All), exactMatch: true).CanonicalCode);
    }
}
