using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes.Pdf;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Crm.Tests;

/// <summary>The PDF of a quote as its reader gets it (CRM-06, ADR 0031). All names and numbers are invented.</summary>
public sealed class QuotePdfTests
{
    private const string Letters = "ğşıİçöü ĞŞIÇÖÜ ₺ €";

    private static readonly CompanyProfile Company = new("Örnek Rulman", "Örnek Mah. No: 1", "0200 000 00 00", "bilgi@ornek.example", "www.ornek.example", "Örnek", "0000000000", null);

    private static QuotePdfLine Line(
        string text = "Rulman", decimal quantity = 2, decimal? net = 90, string currency = "TRY", decimal vat = 20, decimal? list = null, decimal? percent = null, bool alternative = false) =>
        new(alternative, "K-1", text, "Marka", quantity, "Adet", list, percent, net, currency, vat, "Stoktan");

    private static QuotePdfModel Quote(params QuotePdfLine[] lines) => new(
        Company, "TK-000001", 2, IsDraft: false, new(2027, 1, 5), new(2027, 1, 20), "Deneme A.Ş.", "Deneme Cad. No: 2", "Ayşe Yılmaz", "Bakım", "30 gün", "Fabrika teslim",
        "Notlar burada", "Genel koşul metni", "Örnek Banka", "Uğur Işık", ShowDiscount: false, lines);

    private static byte[] Render(QuotePdfModel quote) => new QuotePdf().Render(quote);

    [Fact]
    public void It_says_everything_with_Turkish_letters_numbers_and_dates()
    {
        var file = Render(Quote(Line($"Burç {Letters}", 1234.5m, 1250.1234m)) with { CustomerTitle = $"Kalın {Letters}" });
        var text = PdfText.All(file);

        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(file, 0, 5), StringComparison.Ordinal);
        foreach (var said in new[]
        {
            $"Burç {Letters}", $"Kalın {Letters}", "TEKLİF", "TK-000001 / R2", "05.01.2027", "20.01.2027", "Örnek Rulman", "Örnek Mah. No: 1", "0200 000 00 00", "bilgi@ornek.example",
            "www.ornek.example", "Örnek / 0000000000", "Deneme Cad. No: 2", "Ayşe Yılmaz", "Bakım", "1.234,5", "1.250,1234 TL", "1.543.277,34 TL", "KDV %20", "30 gün", "Fabrika teslim",
            "Notlar burada", "Genel koşul metni", "Örnek Banka", "Uğur Işık", "Kaşe / İmza", "Sayfa 1 / 1", "Stoktan",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("TASLAK", text, StringComparison.Ordinal);
        var document = PdfText.Open(file);
        Assert.Equal(("Teklif TK-000001 / R2", "Örnek Rulman"), (document.Info.Title, document.Info.Author));
        Assert.Equal((595, 842), ((int)document.Pages[0].Width.Point, (int)Math.Round(document.Pages[0].Height.Point)));
    }

    [Fact]
    public void Only_the_embedded_font_is_used()
    {
        var page = PdfText.Open(Render(Quote(Line()) with { IsDraft = true })).Pages[0];
        var fonts = page.Resources.Elements.GetDictionary("/Font")!;

        Assert.All(fonts.Elements.Keys, name => Assert.Contains("Noto", fonts.Elements.GetDictionary(name)!.Elements.GetName("/BaseFont"), StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_quote_repeats_its_header_numbers_its_pages_and_loses_no_line()
    {
        var wide = string.Join(' ', Enumerable.Range(1, 60).Select(i => $"kelime{i}"));
        QuotePdfLine[] lines = [.. Enumerable.Range(1, QuoteLimits.Lines).Select(i => Line($"Satır-{i}. {(i == 50 ? wide : string.Empty)}", alternative: i % 10 == 0))];

        var pages = PdfText.Pages(Render(Quote(lines)));

        Assert.True(pages.Count > 4, $"{pages.Count} pages");
        for (var i = 0; i < pages.Count; i++)
        {
            Assert.Contains($"Sayfa {i + 1} / {pages.Count}", pages[i], StringComparison.Ordinal);
            Assert.Contains("TK-000001 / R2", pages[i], StringComparison.Ordinal);
            Assert.Equal(pages[i].Contains("Satır-", StringComparison.Ordinal), pages[i].Contains("Açıklama Marka Miktar", StringComparison.Ordinal));
        }

        // A row is never split: each stands on one page, whole.
        Assert.All(Enumerable.Range(1, lines.Length), i => Assert.Single(pages, p => p.Contains($"Satır-{i}.", StringComparison.Ordinal)));
        Assert.Contains(pages, p => p.Contains(wide, StringComparison.Ordinal));
    }

    [Fact]
    public void Alternatives_are_printed_and_not_counted_and_currencies_are_not_added()
    {
        var text = PdfText.All(Render(Quote(
            Line(net: 100), Line("Öbür marka", net: 55.5m, alternative: true), Line(net: 10, vat: 10), Line(quantity: 3, net: 7, currency: "EUR"),
            Line(net: 1, currency: "USD", alternative: true))));

        Assert.Contains("Alternatif Öbür marka", text, StringComparison.Ordinal);
        Assert.Contains("111,00 TL", text, StringComparison.Ordinal);
        Assert.Contains(QuotePdf.AlternativesNote, text, StringComparison.Ordinal);
        Assert.Contains("Ara toplam 220,00 TL KDV %10 2,00 TL KDV %20 40,00 TL Genel toplam 262,00 TL", text, StringComparison.Ordinal);
        Assert.Contains("Ara toplam 21,00 EUR KDV %20 4,20 EUR Genel toplam 25,20 EUR", text, StringComparison.Ordinal);
        Assert.Equal(2, text.Split("Genel toplam").Length - 1);
        Assert.DoesNotContain(QuotePdf.AlternativesNote, PdfText.All(Render(Quote(Line()))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_discount_shows_only_when_the_quote_says_so(bool shown)
    {
        QuoteLine line = new()
        {
            Description = "Rulman", Quantity = 2, UnitName = "Adet", ListPrice = 123.45m, DiscountPercent = 17.5m, NetPrice = QuoteMath.Net(123.45m, 17.5m), Currency = "TRY", VatRate = 20,
        };
        var model = QuotePdfModel.Of(
            new Quote { Code = "TK-000001", PartyTitle = "Deneme A.Ş." },
            new QuoteRevision { No = 1, ShowDiscount = shown, InternalNote = "GİZLİNOT", InfoRateUsd = 41.987654m, QuoteDate = new(2027, 1, 5), ValidUntil = new(2027, 1, 20) },
            [line], new QuoteSettings(), Company, null, null, isDraft: false);
        var file = Render(model);
        var (text, raw) = (PdfText.All(file), Encoding.Latin1.GetString(file));

        foreach (var revealing in new[] { "123,45", "17,5", "246,90", "İsk", "İskonto", "Net fiyat", "KDV matrahı" })
        {
            Assert.Equal(shown, text.Contains(revealing, StringComparison.Ordinal));
        }

        Assert.Contains("101,8463 TL", text, StringComparison.Ordinal);
        Assert.Contains("203,69 TL", text, StringComparison.Ordinal);
        Assert.All(new[] { "GİZLİNOT", "41,98" }, hidden => Assert.DoesNotContain(hidden, text, StringComparison.Ordinal));
        Assert.DoesNotContain("123.45", raw, StringComparison.Ordinal);
    }

    /// <summary>Nor do its properties, whatever the quote shows.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_a_discount_comes_from_never_reaches_the_file(bool shown)
    {
        QuoteLine line = new()
        {
            Description = "Rulman", Quantity = 2, UnitName = "Adet", ListPrice = 100, DiscountPercent = 5, NetPrice = 95, Currency = "TRY", VatRate = 20,
            DiscountSource = DiscountSource.Brand, DiscountSourceText = "Marka: GIZLIKURAL",
        };
        var file = Render(QuotePdfModel.Of(
            new Quote { Code = "TK-000001", PartyTitle = "Deneme A.Ş." },
            new QuoteRevision { No = 1, ShowDiscount = shown, QuoteDate = new(2027, 1, 5), ValidUntil = new(2027, 1, 20) }, [line], new QuoteSettings(), Company, null, null, isDraft: false));
        var info = PdfText.Open(file).Info;
        var texts = info.Elements.Keys.Select(key => info.Elements.GetValue(key)?.ToString() ?? string.Empty)
            .Append(PdfText.All(file)).Append(Encoding.Latin1.GetString(file)).Append(Encoding.BigEndianUnicode.GetString(file));

        Assert.All(texts, text => Assert.DoesNotContain("GIZLIKURAL", text, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(QuotePdfLine).GetProperties(), p => p.Name.Contains("Source", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_page_of_a_draft_says_so_and_a_line_without_a_price_is_named()
    {
        var pages = PdfText.Pages(Render(Quote([.. Enumerable.Repeat(Line(), 90), Line(net: null)]) with { IsDraft = true }));

        Assert.True(pages.Count > 2);
        // Large across the page, and in its head.
        Assert.All(pages, page => Assert.Equal(2, page.Split(QuotePdf.DraftMark).Length - 1));
        Assert.Contains(pages, page => page.Contains("Fiyatı yazılmamış kalemler toplama dahil değildir.", StringComparison.Ordinal));
        Assert.Contains("Henüz satır yok.", PdfText.All(Render(Quote() with { IsDraft = true })), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, false, "TK-000001-R1.pdf")]
    [InlineData(12, true, "TK-000001-R12-taslak.pdf")]
    public void The_file_is_named_after_the_revision(int no, bool draft, string name) => Assert.Equal(name, QuotePdfModel.FileName("TK-000001", no, draft));

    /// <summary>The longest texts, without one place to break, stay in their columns; letters the font lacks stop nothing.</summary>
    [Fact]
    public void The_longest_and_strangest_texts_are_printed()
    {
        var all = new QuotePdfLine(
            false, new string('W', QuoteLimits.Code), new string('M', QuoteLimits.Description), new string('G', QuoteLimits.Name), QuoteMath.MaxQuantity, new string('B', QuoteLimits.Name),
            QuoteMath.MaxPrice, 0, 9_999_999.9999m, "TRY", 99.99m, new string('T', QuoteLimits.DeliveryNote));
        var long2000 = string.Join('\n', Enumerable.Repeat("a", QuoteLimits.Notes / 2));
        var text = PdfText.All(Render(Quote(all, all with { IsAlternative = true }, Line("😀 中文 العربية \u0001\t\r\n son")) with
        {
            ShowDiscount = true, Subject = new string('K', QuoteLimits.Subject), Notes = long2000, GeneralTerms = new string('ş', QuoteLimits.Notes), CustomerAddress = new string('A', 500),
        }));

        Assert.Equal(QuoteLimits.Description * 2, text.Split(' ').Where(piece => piece.All(c => c == 'M')).Sum(piece => piece.Length));
        Assert.Contains("son", text, StringComparison.Ordinal);
        Assert.True(text.Count(c => c == 'ş') >= QuoteLimits.Notes);
    }

    public static TheoryData<string, bool> Logos => new()
    {
        { "whole", true }, { "sixteen bits", false }, { "cut", false }, { "header only", false }, { "bytes changed", false }, { "too much inside", false }, { "nothing", false },
        { "jpeg without an end", false },
    };

    /// <summary>Saving a logo proves its header alone (ADR 0033): one that cannot be drawn is left out and the quote is made.</summary>
    [Theory]
    [MemberData(nameof(Logos))]
    public void A_logo_that_cannot_be_drawn_stops_no_quote(string kind, bool drawn)
    {
        var png = Png(60, 20, 8, 60 * 20 * 3);
        byte[] content = kind switch
        {
            "whole" => png,
            "sixteen bits" => Png(60, 20, 16, 60 * 20 * 6),
            "cut" => png[..^40],
            "header only" => png[..33],
            "bytes changed" => [.. png.Select((b, i) => i is > 50 and < 60 ? (byte)(b ^ 0x5A) : b)],
            "too much inside" => Png(60, 20, 8, 50_000_000),
            "jpeg without an end" => [0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0, 20, 0, 60, 1, 1, 0x11, 0, 0xFF, 0xDA, 0, 8, 1, 1, 0, 0, 0x3F, 0, 1, 2, 3],
            _ => [],
        };

        var file = Render(Quote(Line()) with { Company = Company with { Logo = new(content, "image/png", "hash") } });

        Assert.Equal(drawn ? 1 : 0, PdfText.Pictures(file));
        Assert.Contains("Örnek Rulman", PdfText.All(file), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Many_are_made_at_once()
    {
        var files = await Task.WhenAll(Enumerable.Range(1, 16).Select(i => Task.Run(() => Render(Quote(Line($"Satır-{i}."))), TestContext.Current.CancellationToken)));

        Assert.All(files.Select((file, i) => (file, i)), made => Assert.Contains($"Satır-{made.i + 1}.", PdfText.All(made.file), StringComparison.Ordinal));
    }

    /// <summary>A PNG of one colour, whose data unpacks into <paramref name="bytes"/> and the marks of the rows.</summary>
    private static byte[] Png(int width, int height, byte depth, int bytes)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (depth, 2);
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zip.Write(new byte[bytes + height]);
        }

        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Chunk("IHDR", header), .. Chunk("IDAT", packed.ToArray()), .. Chunk("IEND", [])];
    }

    private static byte[] Chunk(string kind, byte[] data)
    {
        byte[] named = [.. Encoding.ASCII.GetBytes(kind), .. data];
        var (length, check) = (new byte[4], new byte[4]);
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        BinaryPrimitives.WriteUInt32BigEndian(check, Crc(named));
        return [.. length, .. named, .. check];
    }

    private static uint Crc(byte[] bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
            }
        }

        return ~crc;
    }
}
