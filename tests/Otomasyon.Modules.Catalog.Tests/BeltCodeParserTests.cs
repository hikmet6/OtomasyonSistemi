using System.Globalization;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using static Otomasyon.Modules.Catalog.Tests.BeltTestProfiles;

namespace Otomasyon.Modules.Catalog.Tests;

public sealed class BeltCodeParserTests
{
    private static BeltParseResult Parse(string? text) => BeltCodeParser.Parse(text, All);

    private static ParsedBeltCode Code(string text)
    {
        var result = Parse(text);
        return Assert.IsType<ParsedBeltCode>(result, exactMatch: true);
    }

    private static string Reason(string? text) => Assert.IsType<UnrecognizedBeltCode>(Parse(text), exactMatch: true).Reason;

    [Theory]
    [InlineData("SPC 5300 Lw")]
    [InlineData("SPC5300")]
    [InlineData("spc-5300-lw")]
    [InlineData("SPC 5300 Ld")]
    [InlineData("SPC5300LW")]
    [InlineData("  spc 5300 LW  ")]
    [InlineData("SPC.5300.Lw")]
    [InlineData("SPC 5300 Lp")]
    public void Ways_of_writing_one_narrow_belt_give_one_canonical_code(string text)
    {
        var code = Code(text);

        Assert.Equal("SPC5300LW", code.CanonicalCode);
        Assert.Same(SPC, code.Profile);
        Assert.Equal(5300, code.ReferenceLengthMm);
        Assert.Equal(BeltLengthType.Lw, code.LengthType);
    }

    [Fact]
    public void Spc_5300_lw_and_spc5300_are_the_same_base_code() =>
        Assert.Equal(Code("SPC 5300 Lw").CanonicalCode, Code("SPC5300").CanonicalCode);

    [Fact]
    public void A_length_without_a_type_takes_the_profile_default_and_says_so()
    {
        var implicitType = Code("SPC5300");
        var explicitType = Code("SPC 5300 Lw");

        Assert.False(implicitType.LengthTypeExplicit);
        Assert.Equal(BeltLengthType.Lw, implicitType.LengthType);
        Assert.True(explicitType.LengthTypeExplicit);
    }

    [Theory]
    [InlineData("B 1350 Li", "B", "B1350LI")]
    [InlineData("B1350", "B", "B1350LI")]
    [InlineData("BX 1350", "BX", "BX1350LI")]
    [InlineData("bx-1350-li", "BX", "BX1350LI")]
    [InlineData("XPB 1250", "XPB", "XPB1250LW")]
    [InlineData("PB 1250", "PB", "PB1250LI")]
    [InlineData("3V 1250", "3V", "3V1250LA")]
    [InlineData("5V1250", "5V", "5V1250LA")]
    public void The_longest_profile_code_wins(string text, string profile, string canonical)
    {
        var code = Code(text);

        Assert.Equal(profile, code.Profile.Code);
        Assert.Equal(canonical, code.CanonicalCode);
    }

    [Theory]
    [InlineData("SPC 5244 Li")]
    [InlineData("SPC 5338 La")]
    [InlineData("SPC 5300 Lw")]
    public void The_same_narrow_belt_written_in_another_length_type_gives_the_same_canonical_code(string text) =>
        Assert.Equal("SPC5300LW", Code(text).CanonicalCode);

    [Theory]
    [InlineData("B 1350 Li")]
    [InlineData("B 1390 Lw")]
    [InlineData("B 1390 Ld")]
    [InlineData("B 1419 La")]
    public void The_same_classic_belt_written_in_another_length_type_gives_the_same_canonical_code(string text)
    {
        var code = Code(text);

        Assert.Equal("B1350LI", code.CanonicalCode);
        Assert.True(code.LengthTypeExplicit);
    }

    [Fact]
    public void Another_length_type_without_the_offset_in_the_table_is_not_converted()
    {
        var reason = Reason("SPB 1350 Li");

        Assert.Contains("fark", reason, StringComparison.Ordinal);
        Assert.Contains("SPB", reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("en-US")]
    [InlineData("")]
    public void Upper_casing_does_not_depend_on_the_culture(string cultureName)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            Assert.Equal("B1350LI", Code("b 1350 li").CanonicalCode);
            Assert.Equal("B1350LI", Code("B 1350 Lİ").CanonicalCode);
            Assert.Equal("B1350LI", Code("b 1350 lı").CanonicalCode);
            Assert.Equal("SPC5300LW", Code("spc5300").CanonicalCode);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData("6PK1200")]
    [InlineData("6 PK 1200")]
    [InlineData("6-pk-1200")]
    [InlineData("6pk 1200")]
    public void A_poly_v_belt_is_rib_count_profile_and_length(string text)
    {
        var code = Code(text);

        Assert.Equal("6PK1200", code.CanonicalCode);
        Assert.Same(PK, code.Profile);
        Assert.Equal(6, code.RibCount);
        Assert.Equal(1200, code.ReferenceLengthMm);
        Assert.Null(code.WidthMm);
        Assert.Null(code.LengthType);
    }

    [Theory]
    [InlineData("1200-8M-30")]
    [InlineData("1200 8M 30")]
    [InlineData("1200-8m-30")]
    [InlineData("12008M30")]
    [InlineData("HTD 1200-8M-30")]
    [InlineData("1200-HTD8M-30")]
    [InlineData("1200 HTD 8M 30")]
    [InlineData("8M-1200-30")]
    [InlineData("8M 1200 30")]
    public void A_timing_belt_is_length_profile_and_width(string text)
    {
        var code = Code(text);

        Assert.Equal("12008M30", code.CanonicalCode);
        Assert.Same(M8, code.Profile);
        Assert.Equal(1200, code.ReferenceLengthMm);
        Assert.Equal(30, code.WidthMm);
        Assert.Null(code.RibCount);
        Assert.Null(code.LengthType);
    }

    [Fact]
    public void Dashes_and_blanks_in_a_timing_belt_mean_the_same() =>
        Assert.Equal(Code("1200-8M-30"), Code("1200 8M 30"));

    [Theory]
    [InlineData("1400-14M-40", "140014M40")]
    [InlineData("T5 1000 25", "1000T525")]
    [InlineData("1000-AT5-25", "1000AT525")]
    public void Timing_profiles_with_letters_and_digits_are_found(string text, string canonical) =>
        Assert.Equal(canonical, Code(text).CanonicalCode);

    [Theory]
    [InlineData("17x1350", 17, 1350)]
    [InlineData("17X1350", 17, 1350)]
    [InlineData("17*1350", 17, 1350)]
    [InlineData("17×1350", 17, 1350)]
    [InlineData("17 x 1350", 17, 1350)]
    [InlineData("17 X 1350", 17, 1350)]
    [InlineData(" 17 * 1350 ", 17, 1350)]
    [InlineData("16,3x1350", 16.3, 1350)]
    [InlineData("16.3x1350", 16.3, 1350)]
    [InlineData("22x5300", 22, 5300)]
    public void Width_by_length_is_a_size_query_not_a_base_code(string text, double width, int length)
    {
        var query = Assert.IsType<BeltSizeQuery>(Parse(text), exactMatch: true);

        Assert.Equal((decimal)width, query.TopWidthMm);
        Assert.Equal(length, query.LengthMm);
    }

    [Theory]
    [InlineData("17x1350")]
    [InlineData("17X1350")]
    [InlineData("17*1350")]
    [InlineData("17×1350")]
    [InlineData("17 x 1350")]
    public void Every_way_of_writing_a_size_query_gives_the_same_query(string text) =>
        Assert.Equal(new BeltSizeQuery(17, 1350), Parse(text));

    [Theory]
    [InlineData("B53")]
    [InlineData("B 53")]
    [InlineData("b53")]
    [InlineData("B 120")]
    // Only classic profiles have inch designations (B53); a narrow one with a short number is out of range.
    public void A_profile_with_a_short_number_is_an_inch_designation_not_a_base_code(string text) =>
        Assert.IsType<InchDesignation>(Parse(text), exactMatch: true);

    [Theory]
    [InlineData("QQ 1350", "profil")]
    [InlineData("B 1350 Lx", "LX")]
    [InlineData("SPC", "uzunluğu")]
    [InlineData("SPC Lw", "uzunluğu")]
    [InlineData("SPC 40000", "uzunluğu")]
    [InlineData("B 120 Li", "uzunluğu")]
    [InlineData("SPC 100", "uzunluğu")]
    [InlineData("XPB 53", "uzunluğu")]
    [InlineData("PK1200", "kanal")]
    [InlineData("1200-8M", "genişlik")]
    [InlineData("6004", "profil")]
    [InlineData("S PC 5300", "profil")]
    [InlineData("SPC 5300 Lw!", "karakter")]
    [InlineData("", "boş")]
    [InlineData("  ", "boş")]
    [InlineData(null, "boş")]
    public void What_cannot_be_read_says_why_in_turkish(string? text, string reasonPart) =>
        Assert.Contains(reasonPart, Reason(text), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void A_passive_profile_still_parses_so_searches_keep_finding_it()
    {
        var passive = V("SPZ", BeltKind.Narrow, BeltStructure.Plain, 9.7m, BeltLengthType.Lw, isActive: false);

        var code = Assert.IsType<ParsedBeltCode>(BeltCodeParser.Parse("SPZ 1000", [passive]), exactMatch: true);

        Assert.Equal("SPZ1000LW", code.CanonicalCode);
        Assert.False(code.Profile.IsActive);
    }

    /// <summary>The parser still reads a size query; whether any profile has that width is the search's concern.</summary>
    [Fact]
    public void Without_profiles_a_size_query_is_still_read_but_no_belt_code_is()
    {
        Assert.IsType<UnrecognizedBeltCode>(BeltCodeParser.Parse("SPC5300", []), exactMatch: true);
        Assert.IsType<BeltSizeQuery>(BeltCodeParser.Parse("17x1350", []), exactMatch: true);
    }
}
