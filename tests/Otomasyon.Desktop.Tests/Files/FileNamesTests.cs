using Otomasyon.Desktop.Files;

namespace Otomasyon.Desktop.Tests.Files;

/// <summary>The server names a file; Windows does not take every name, and none may lead out of the folder the person chooses.</summary>
public sealed class FileNamesTests
{
    [Theory]
    [InlineData("TK-000002-R1.pdf", "TK-000002-R1.pdf")]
    [InlineData("Stok Durumu (şubat) ğüıİöç.xlsx", "Stok Durumu (şubat) ğüıİöç.xlsx")]
    [InlineData("2027/01 <ocak>: \"stok\"|*?.xlsx", "2027_01 _ocak__ _stok____.xlsx")]
    [InlineData("..\\..\\Windows\\kötü.pdf", ".._.._Windows_kötü.pdf")]
    [InlineData("C:\\kötü.pdf", "C__kötü.pdf")]
    [InlineData("liste.xlsx:gizli", "liste.xlsx_gizli")]
    [InlineData("satır\r\nsonu\0.pdf", "satır__sonu_.pdf")]
    [InlineData("  teklif.pdf. . ", "teklif.pdf")]
    [InlineData("NUL", "_NUL")]
    [InlineData("com1.pdf", "_com1.pdf")]
    [InlineData("nul .tar.pdf", "_nul .tar.pdf")]
    [InlineData("COM10.pdf", "COM10.pdf")]
    [InlineData("", "dosya")]
    [InlineData(" ... ", "dosya")]
    public void Windows_takes_what_comes_out(string name, string cleaned)
    {
        Assert.Equal(cleaned, FileNames.Clean(name));
        Assert.Equal(cleaned, FileNames.Clean(cleaned));
    }

    [Fact]
    public void A_long_name_is_cut_and_keeps_its_ending()
    {
        Assert.Equal(new string('a', 115) + ".xlsx", FileNames.Clean(new string('a', 300) + ".xlsx"));
        Assert.Equal(120, FileNames.Clean(new string('a', 10) + "." + new string('b', 300)).Length);
    }

    [Theory]
    [InlineData("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Excel dosyası", ".xlsx")]
    [InlineData("application/pdf", "PDF dosyası", ".pdf")]
    [InlineData("image/png", "Bütün dosyalar", ".*")]
    public void The_window_knows_what_sort_of_file_it_is(string contentType, string words, string extension) =>
        Assert.Equal(new FileKind(words, extension), FileKind.Of(contentType));
}
