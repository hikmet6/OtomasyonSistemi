using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes.Pdf;
using Otomasyon.Modules.Organization.Contracts;
using PdfSharp.Drawing;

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

    private static byte[] Render(QuotePdfModel quote) => RenderAsync(quote).GetAwaiter().GetResult();

    private static Task<byte[]> RenderAsync(QuotePdfModel quote) => new QuotePdf(NullLogger<QuotePdf>.Instance).RenderAsync(quote, TestContext.Current.CancellationToken);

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
        var text = PdfText.All(file);

        foreach (var revealing in new[] { "123,45", "17,5", "246,90", "İsk", "İskonto", "Net fiyat", "KDV matrahı" })
        {
            Assert.Equal(shown, text.Contains(revealing, StringComparison.Ordinal));
        }

        Assert.Contains("101,8463 TL", text, StringComparison.Ordinal);
        Assert.Contains("203,69 TL", text, StringComparison.Ordinal);
        Assert.All(new[] { "GİZLİNOT", "41,98" }, hidden => Assert.DoesNotContain(hidden, text, StringComparison.Ordinal));

        // What a reader shows as the properties of the file: no more than these, whether the discount is printed or not.
        var document = PdfText.Open(file);
        var said = document.Info.Elements.Where(entry => entry.Key is not ("/CreationDate" or "/ModDate" or "/Producer" or "/Creator")).ToDictionary(entry => entry.Key, entry => document.Info.Elements.GetString(entry.Key));
        Assert.Equal(new() { ["/Title"] = "Teklif TK-000001 / R1", ["/Author"] = "Örnek Rulman" }, said);
        if (document.Internals.Catalog.Elements.GetDictionary("/Metadata") is { } metadata)
        {
            var xmp = Encoding.UTF8.GetString(metadata.Stream.UnfilteredValue);
            Assert.All(new[] { "123.45", "123,45", "17.5", "17,5", "skonto" }, hidden => Assert.DoesNotContain(hidden, xmp, StringComparison.Ordinal));
        }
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

    /// <summary>The names as people write them come out in one piece: a brand cut in the middle reads like a mistake.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Units_and_brands_are_not_cut(bool discount)
    {
        string[] units = ["Kilogram", "Santimetre", "Milimetre", "Metrekare"], brands = ["SCHAEFFLER", "CONTINENTAL", "MITSUBOSHI", "MEGADYNE"];
        var file = Render(Quote([.. units.Zip(brands, (unit, brand) => Line() with { UnitName = unit, BrandName = brand })]) with { ShowDiscount = discount });

        var pieces = PdfText.Pieces(file).Select(piece => piece.Text).ToList();
        Assert.All(units.Concat(brands), name => Assert.Contains(name, pieces));
        AssertInColumns(file);
    }

    [Fact]
    public void A_wrapped_line_begins_at_the_margin()
    {
        var words = "Uzun notlar sayfanın genişliğinde sarar ve gerekirse sonraki sayfaya geçer.".Split(' ');
        var file = Render(Quote(Line()) with { Notes = string.Join(' ', Enumerable.Repeat(words, 26).SelectMany(w => w)) });

        var lines = PdfText.Pieces(file).Where(piece => words.Contains(piece.Text)).GroupBy(piece => (piece.Page, piece.Y)).Select(line => line.Min(piece => piece.X)).ToList();
        Assert.True(lines.Count > 10, $"{lines.Count} lines");
        Assert.Single(lines.Select(x => Math.Round(x, 1)).Distinct());
    }

    /// <summary>Blocks that no page end may part: an address of very many lines, and the totals of very many rates.</summary>
    [Fact]
    public void Nothing_runs_off_the_end_of_a_page()
    {
        var many = string.Join('\n', Enumerable.Range(1, 100).Select(i => $"x{i}"));
        var file = Render(Quote([.. Enumerable.Range(0, 60).Select(i => Line(vat: i * 0.25m))]) with { CustomerAddress = many, Company = Company with { Address = many } });

        var pieces = PdfText.Pieces(file);
        Assert.Equal(200, pieces.Count(piece => piece.Text.StartsWith('x')));
        Assert.Contains("KDV %14,75", PdfText.All(file), StringComparison.Ordinal);
        // Below the text stands the footer alone: "TK-000001 / R2" and "Sayfa 1 / 4".
        Assert.All(pieces.Where(piece => piece.Y < 48), piece => Assert.True(piece.Text is "TK-" or "000001" or "/" or "R2" or "Sayfa" || int.TryParse(piece.Text, out _), piece.Text));
    }

    /// <summary>No text of the table of lines reaches over the line to its right.</summary>
    private static void AssertInColumns(byte[] file)
    {
        using var measure = XGraphics.CreateMeasureContext(new XSize(1000, 1000), XGraphicsUnit.Point, XPageDirection.Downwards);
        var borders = PdfText.Borders(file).ToLookup(border => border.Page);
        var inside = 0;
        foreach (var piece in PdfText.Pieces(file).Where(piece => Math.Abs(piece.Size - 7) < 0.01))
        {
            var right = borders[piece.Page].Where(border => border.X > piece.X && border.Bottom < piece.Y && border.Top > piece.Y).Select(border => border.X).DefaultIfEmpty().Min();
            var end = piece.X + measure.MeasureString(piece.Text, new XFont(QuotePdfFonts.Family, 7, piece.Bold ? XFontStyleEx.Bold : XFontStyleEx.Regular)).Width;
            Assert.True(end <= right, $"{piece.Text} ends at {end:0.0}, its column at {right:0.0}");
            inside++;
        }

        Assert.True(inside > 10, $"{inside} texts");
    }

    /// <summary>The longest texts, without one place to break, stay in their columns; letters the font lacks stop nothing.</summary>
    [Fact]
    public void The_longest_and_strangest_texts_are_printed()
    {
        var all = new QuotePdfLine(
            false, new string('W', QuoteLimits.Code), new string('M', QuoteLimits.Description), new string('G', QuoteLimits.Name), QuoteMath.MaxQuantity, new string('B', QuoteLimits.Name),
            QuoteMath.MaxPrice, 0, 9_999_999.9999m, "TRY", 99.99m, new string('T', QuoteLimits.DeliveryNote));
        var long2000 = string.Join('\n', Enumerable.Repeat("a", QuoteLimits.Notes / 2));
        var file = Render(Quote(all, all with { IsAlternative = true }, Line("😀 中文 العربية \u0001\t\r\n son")) with
        {
            ShowDiscount = true, Subject = new string('K', QuoteLimits.Subject), Notes = long2000, GeneralTerms = new string('ş', QuoteLimits.Notes), CustomerAddress = new string('A', 500),
        });
        var text = PdfText.All(file);

        AssertInColumns(file);

        Assert.Equal(QuoteLimits.Description * 2, text.Split(' ').Where(piece => piece.All(c => c == 'M')).Sum(piece => piece.Length));
        Assert.Contains("son", text, StringComparison.Ordinal);
        Assert.True(text.Count(c => c == 'ş') >= QuoteLimits.Notes);
    }

    public static TheoryData<string, bool> Logos => new()
    {
        { "whole", true }, { "sixteen bits", true }, { "cut", false }, { "header only", false }, { "bytes changed", false }, { "too much inside", false }, { "nothing", false }, { "junk behind it", true }, { "large, junk behind it", true },
        { "jpeg without an end", false },
        { "large", true }, { "large, cut", false }, { "large, bytes changed", false }, { "larger than a logo", false },
    };

    private static readonly byte[] Junk = [.. Enumerable.Range(1, 200).Select(i => (byte)((i * 37) | 1))];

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
            "junk behind it" => [.. png, .. Junk],
            "large, junk behind it" => [.. Png(1400, 20, 8, 1400 * 20 * 3), .. Junk],
            "large" => Png(1400, 20, 8, 1400 * 20 * 3),
            "large, cut" => Png(1400, 20, 8, 1400 * 20),
            "large, bytes changed" => [.. Png(1400, 20, 8, 1400 * 20 * 3).Select((b, i) => i is > 50 and < 60 ? (byte)(b ^ 0x5A) : b)],
            "larger than a logo" => Png(30_000, 20, 8, 100),
            "jpeg without an end" => [0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0, 20, 0, 60, 1, 1, 0x11, 0, 0xFF, 0xDA, 0, 8, 1, 1, 0, 0, 0x3F, 0, 1, 2, 3],
            _ => [],
        };

        var file = Render(Quote(Line()) with { Company = Company with { Logo = new(content, "image/png", "hash") } });

        Assert.Equal(drawn ? 1 : 0, PdfText.Pictures(file));
        Assert.Contains("Örnek Rulman", PdfText.All(file), StringComparison.Ordinal);
    }

    /// <summary>The library puts the pixels into the file nearly unpacked; a picture of 3000 pixels a side made 26 MB of it.</summary>
    [Fact]
    public void A_large_logo_makes_no_large_file()
    {
        var png = PngTests.Png(3000, 3000, 2, 8, (x, y) => ((byte)((x * 7 / 10) + (y * 27 / 10)), (byte)((x * 14 / 10) + (y * 18 / 10)), (byte)((x * 21 / 10) + (y * 9 / 10)), 255));

        var file = Render(Quote(Line()) with { Company = Company with { Logo = new(png, "image/png", "hash") } });

        Assert.Equal((429, 429), Assert.Single(PdfText.PictureSizes(file)));
        Assert.True(file.Length < 800_000, $"{file.Length} bytes");
    }

    [Fact]
    public async Task A_logo_is_made_ready_once_until_there_is_another()
    {
        var log = new Heard();
        var pdf = new QuotePdf(log);
        async Task<int> PicturesAsync(byte[] content, string hash) => PdfText.Pictures(
            await pdf.RenderAsync(Quote(Line()) with { Company = Company with { Logo = new(content, "image/png", hash) } }, TestContext.Current.CancellationToken));
        var large = Png(1400, 20, 8, 1400 * 20 * 3);

        Assert.Equal(1, await PicturesAsync(large, "first"));
        // The same hash is the same logo: its bytes are not read again. Another hash is another one.
        Assert.Equal(1, await PicturesAsync(large[..^40], "first"));
        Assert.Empty(log.Said);
        Assert.Equal(0, await PicturesAsync(large[..^40], "second"));
        Assert.Equal(0, await PicturesAsync(large[..^40], "second"));
        Assert.Contains("second", Assert.Single(log.Said), StringComparison.Ordinal); // told once, not with every quote
        Assert.Equal(1, await PicturesAsync(large, "third"));
    }

    [Fact]
    public async Task Who_gives_up_leaves_the_queue()
    {
        using var given = new CancellationTokenSource();
        await given.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new QuotePdf(NullLogger<QuotePdf>.Instance).RenderAsync(Quote(Line()), given.Token));
        Assert.NotEmpty(await RenderAsync(Quote(Line())));
    }

    /// <summary>The first quote keeps its turn until the test lets it go: who gives up meanwhile goes at once, and the next one comes through.</summary>
    [Fact]
    public async Task Who_gives_up_while_waiting_leaves_the_queue()
    {
        using var begun = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var ct = TestContext.Current.CancellationToken;
        var first = Task.Run(() => RenderAsync(Quote() with
        {
            Lines = new Watched(() =>
            {
                begun.Set();
                go.Wait(TimeSpan.FromSeconds(30), ct);
            }),
        }), ct);
        try
        {
            Assert.True(begun.Wait(TimeSpan.FromSeconds(30), ct));
            using var given = new CancellationTokenSource();
            var second = new QuotePdf(NullLogger<QuotePdf>.Instance).RenderAsync(Quote(Line()), given.Token);
            Assert.False(second.IsCompleted);
            await given.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(10), ct));
            Assert.False(first.IsCompleted);
        }
        finally
        {
            go.Set();
        }

        Assert.NotEmpty(await first);
        Assert.NotEmpty(await RenderAsync(Quote(Line())).WaitAsync(TimeSpan.FromSeconds(30), ct));
    }

    [Fact]
    public async Task A_quote_that_breaks_gives_its_turn_back()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RenderAsync(Quote() with { Lines = new Watched(() => throw new InvalidOperationException()) }));
        Assert.NotEmpty(await RenderAsync(Quote(Line())).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    /// <summary>Word copies its own line break (Shift+Enter) as a vertical tab, which the font would print as a box.</summary>
    [Fact]
    public void A_vertical_tab_is_a_line_break()
    {
        var file = Render(Quote(Line("Bir\viki")) with { Notes = "ilksatır\vsonsatır", CustomerAddress = string.Join('\v', Enumerable.Range(1, 12).Select(i => $"Adres{i}")) });

        var pieces = PdfText.Pieces(file);
        var (upper, lower) = (pieces.Single(p => p.Text == "ilksatır"), pieces.Single(p => p.Text == "sonsatır"));
        Assert.Equal(upper.X, lower.X, 0.1);
        Assert.True(upper.Y > lower.Y + 5);
        Assert.Equal(pieces.Single(p => p.Text == "Bir").Y, pieces.Single(p => p.Text == "iki").Y, 0.1); // a cell of the lines is one line
        Assert.Contains("Adres12", PdfText.All(file), StringComparison.Ordinal);
        Assert.DoesNotContain("?", PdfText.All(file), StringComparison.Ordinal);
    }

    /// <summary>The lines of a quote; <paramref name="read"/> happens when they are read first.</summary>
    private sealed class Watched(Action read) : IReadOnlyList<QuotePdfLine>
    {
        private readonly QuotePdfLine[] lines = [Line()];
        private bool begun;

        public int Count => Read().Length;

        public QuotePdfLine this[int index] => Read()[index];

        public IEnumerator<QuotePdfLine> GetEnumerator() => Read().AsEnumerable().GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        private QuotePdfLine[] Read()
        {
            if (!begun)
            {
                begun = true;
                read();
            }

            return lines;
        }
    }

    private sealed class Heard : ILogger<QuotePdf>
    {
        public List<string> Said { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Said.Add(formatter(state, exception));
    }

    [Fact]
    public async Task Many_are_made_at_once()
    {
        var files = await Task.WhenAll(Enumerable.Range(1, 16).Select(i => Task.Run(() => RenderAsync(Quote(Line($"Satır-{i}."))), TestContext.Current.CancellationToken)));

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

        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. PngTests.Chunk("IHDR", header), .. PngTests.Chunk("IDAT", packed.ToArray()), .. PngTests.Chunk("IEND", [])];
    }
}
