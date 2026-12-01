using Otomasyon.Modules.Parties;

namespace Otomasyon.Modules.Parties.Tests;

public sealed class TaxNumberTests
{
    // Worked out by hand from the official algorithm; see the comments in each case.
    [Theory]
    [InlineData("1234567890")] // every term is 0, so the check digit is 0
    [InlineData("1111111114")] // terms 0+9+7+7+3+8+5+3+4 = 46, check digit (10 - 6) % 10 = 4
    public void A_vkn_with_the_right_check_digit_is_valid(string vkn) => Assert.True(TaxNumber.IsValidVkn(vkn));

    [Theory]
    [InlineData("1111111115")] // wrong check digit
    [InlineData("1234567891")]
    [InlineData("111111111")] // 9 digits
    [InlineData("11111111140")] // 11 digits
    [InlineData("")]
    [InlineData("11111a1114")]
    [InlineData(" 111111114")]
    public void A_vkn_with_a_wrong_check_digit_or_length_or_characters_is_invalid(string vkn) => Assert.False(TaxNumber.IsValidVkn(vkn));

    [Fact]
    public void A_null_vkn_is_invalid() => Assert.False(TaxNumber.IsValidVkn(null));

    [Theory]
    [InlineData("10000000146")] // d10 = ((1+0+0+0+1)*7 - 0) % 10 = 4; d11 = (1+1+4) % 10 = 6
    [InlineData("11111111110")] // d10 = (5*7 - 4) % 10 = 1; d11 = 10 % 10 = 0
    public void A_tckn_with_both_check_digits_right_is_valid(string tckn) => Assert.True(TaxNumber.IsValidTckn(tckn));

    [Theory]
    [InlineData("10000000147")] // wrong 11th digit
    [InlineData("10000000046")] // wrong 10th digit
    [InlineData("01234567890")] // starts with 0
    [InlineData("1000000014")] // 10 digits
    [InlineData("100000001460")] // 12 digits
    [InlineData("1000000014x")]
    [InlineData("")]
    public void A_tckn_with_a_wrong_check_digit_or_length_or_a_leading_zero_is_invalid(string tckn) => Assert.False(TaxNumber.IsValidTckn(tckn));

    [Fact]
    public void A_null_tckn_is_invalid() => Assert.False(TaxNumber.IsValidTckn(null));

    [Fact]
    public void Only_ascii_digits_count_as_digits()
    {
        // Arabic-Indic digits are Unicode digits, but nobody can type a VKN with them.
        Assert.False(TaxNumber.IsValidVkn("١١١١١١١١١٤"));
    }
}
