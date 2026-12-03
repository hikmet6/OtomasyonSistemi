using Otomasyon.Modules.Catalog.Belts;

namespace Otomasyon.Modules.Catalog.Tests;

public sealed class BeltSearchTests
{
    [Theory]
    [InlineData("100x300")]
    [InlineData("100X300")]
    [InlineData("100*300")]
    [InlineData("100×300")]
    [InlineData(" 100 x 300 ")]
    public void Every_spelling_of_a_size_reads_as_one_text(string text) =>
        Assert.Equal("100X300", BeltSearch.SizeText(text));

    [Theory]
    [InlineData("SPC 5300")]
    [InlineData("Rulman kutusu 100x300")]
    [InlineData("")]
    [InlineData(null)]
    public void A_text_that_is_no_size_has_no_size_text(string? text) =>
        Assert.Null(BeltSearch.SizeText(text));
}
