using System.Globalization;

namespace Otomasyon.SharedKernel.Tests;

public sealed class NaturalCodeTests
{
    [Theory]
    [InlineData("AA2", "AA012")]
    [InlineData("AA10", "AA0210")]
    [InlineData("AB01", "AB011")]
    [InlineData("AB1", "AB011")]
    [InlineData("PALET-10", "PALET-0210")]
    [InlineData("ab01", "AB011")]
    [InlineData("A0", "A00")]
    [InlineData("12A3", "0212A013")]
    public void Writes_each_digit_run_without_leading_zeros_behind_its_length(string code, string key) =>
        Assert.Equal(key, NaturalCode.SortKey(code));

    [Fact]
    public void Sorting_by_key_then_code_gives_the_natural_order()
    {
        string[] codes = ["AA10", "PALET-10", "AA2", "B5", "AA1", "PALET-2", "AB01", "10", "2"];

        var sorted = codes.OrderBy(NaturalCode.SortKey, StringComparer.Ordinal).ThenBy(c => c, StringComparer.Ordinal).ToList();

        Assert.Equal(["2", "10", "AA1", "AA2", "AA10", "AB01", "B5", "PALET-2", "PALET-10"], sorted);
    }

    [Fact]
    public void Compare_gives_the_same_order_as_the_key()
    {
        string[] codes = ["AA10", "PALET-10", "AA2", "B5", "AA1", "PALET-2", "AB01", "AB1", "10", "2"];

        var sorted = codes.Order(NaturalCode.Comparer).ToList();

        Assert.Equal(["2", "10", "AA1", "AA2", "AA10", "AB01", "AB1", "B5", "PALET-2", "PALET-10"], sorted);
    }

    [Fact]
    public void Codes_with_the_same_key_are_told_apart_by_the_code()
    {
        Assert.Equal(NaturalCode.SortKey("AB01"), NaturalCode.SortKey("AB1"));
        Assert.True(NaturalCode.Compare("AB01", "AB1") < 0);
        Assert.True(NaturalCode.Compare("AB1", "AB01") > 0);
        Assert.Equal(0, NaturalCode.Compare("AB1", "AB1"));
    }

    [Fact]
    public void Digits_come_before_letters() =>
        Assert.True(NaturalCode.Compare("A1", "AB") < 0);

    [Fact]
    public void A_twenty_digit_run_keeps_its_order()
    {
        var big = new string('9', 20);
        var smaller = "1" + new string('0', 19);

        Assert.Equal("20" + big, NaturalCode.SortKey(big));
        Assert.True(NaturalCode.Compare(smaller, big) < 0);
        Assert.True(NaturalCode.Compare("9", smaller) < 0);
    }

    [Fact]
    public void The_turkish_culture_changes_nothing()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            Assert.Equal("AI012", NaturalCode.SortKey("ai2"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
