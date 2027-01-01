using System.Globalization;
using Microsoft.Extensions.Logging;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Otomasyon.Modules.Crm.Quotes.Pdf;

/// <summary>The quote on A4, upright (ADR 0031). The amounts are <see cref="QuoteMath"/>'s; nothing is counted here.</summary>
internal sealed partial class QuotePdf(ILogger<QuotePdf> logger) : IQuotePdf
{
    /// <summary>What follows the code on every page of a draft.</summary>
    public const string DraftMark = "TASLAK";

    public const string AlternativesNote = "Alternatif kalemler toplama dahil değildir.";

    private const double Side = 1;
    private const double PageWidth = 21 - (2 * Side);
    private const double CellPadding = 0.08;
    private const double BaseSize = 9;
    private const double TableSize = 7;
    private const double LogoWidth = 5.5;
    private const double LogoHeight = 1.9;

    /// <summary>In points: a word this close to the edge of its place is cut, the library measures a little differently.</summary>
    private const double CutMargin = 1;

    /// <summary>Above this a line and its first alternative might not fit on one page together.</summary>
    private const int KeptDescription = 200;

    /// <summary>More rows of totals than this may go on over the end of the page; held together they could run off it.</summary>
    private const int KeptTotals = 20;

    /// <summary>An address is printed in a block that no page end can part, so it has no more lines of its own than this.</summary>
    private const int AddressLines = 8;

    private static readonly Color Ink = new(33, 37, 41);
    private static readonly Color Quiet = new(95, 102, 110);
    private static readonly Color Rule = new(190, 195, 200);
    private static readonly Color Shade = new(238, 240, 243);
    private static readonly Color Draft = new(190, 30, 30);

    /// <summary>The Turkish way to write numbers, without asking the computer's own list of cultures.</summary>
    private static readonly NumberFormatInfo Numbers = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = ".", NegativeSign = "−" };

    /// <summary>The library keeps its fonts and measures in common tables; one quote at a time is fast enough.</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    private readonly Lock logoGate = new();

    /// <summary>The logo of the company, ready to be drawn, by the hash of its bytes: there is one, so the last is enough.</summary>
    private (string? Hash, byte[]? Content) ready;

    /// <summary>The hash of the last logo that could not be drawn: that is said once, not with every quote. Changed by who has the turn.</summary>
    private string? leftOut;

    public async Task<byte[]> RenderAsync(QuotePdfModel quote, CancellationToken cancellationToken)
    {
        // Before the turn is taken: a large logo is worked on once, and the quotes of others need not wait for it.
        var logo = ReadyLogo(quote.Company.Logo);
        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            QuotePdfFonts.Install();
            var sheet = new Sheet(quote, logo);
            var file = sheet.Make();
            if (quote.Company.Logo is { } wanted && !sheet.HasLogo && leftOut != wanted.Hash)
            {
                leftOut = wanted.Hash;
                LogLogoLeftOut(wanted.Hash, wanted.ContentType, wanted.Content.Length);
            }

            return file;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private byte[]? ReadyLogo(CompanyLogo? logo)
    {
        if (logo is null)
        {
            return null;
        }

        lock (logoGate)
        {
            if (ready.Hash != logo.Hash)
            {
                ready = (logo.Hash, QuotePdfLogo.Ready(logo.Content));
            }

            return ready.Content;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The company logo {Hash} ({Type}, {Bytes} bytes) cannot be drawn; quotes are printed without it.")]
    private partial void LogLogoLeftOut(string hash, string type, int bytes);

    internal static string Amount(decimal amount, string currency) => $"{amount.ToString("#,##0.00", Numbers)} {Symbol(currency)}";

    internal static string Price(decimal price, string currency) => $"{price.ToString("#,##0.00##", Numbers)} {Symbol(currency)}";

    internal static string Percent(decimal percent) => $"%{percent.ToString("0.##", Numbers)}";

    internal static string Quantity(decimal quantity) => quantity.ToString("#,##0.###", Numbers);

    private static string Symbol(string currency) => currency == "TRY" ? "TL" : currency;

    private static string Day(DateOnly day) => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>A column of the lines: its title, its width in cm and what it says of a line.</summary>
    private sealed record Column(string Title, double Width, ParagraphAlignment Alignment, Func<QuotePdfLine, string?> Text);

    private sealed class Sheet(QuotePdfModel quote, byte[]? logoContent)
    {
        private readonly XGraphics measure = XGraphics.CreateMeasureContext(new XSize(1000, 1000), XGraphicsUnit.Point, XPageDirection.Downwards);

        public bool HasLogo { get; private set; }

        private string Title => $"{quote.Code} / R{quote.RevisionNo}";

        public byte[] Make()
        {
            var document = new Document { Culture = CultureInfo.InvariantCulture };
            (document.Info.Title, document.Info.Author) = ($"Teklif {Title}", quote.Company.Name);
            var normal = document.Styles[StyleNames.Normal]!;
            (normal.Font.Name, normal.Font.Size, normal.Font.Color) = (QuotePdfFonts.Family, BaseSize, Ink);

            var section = document.AddSection();
            var page = section.PageSetup;
            (page.PageFormat, page.Orientation, page.DifferentFirstPageHeaderFooter) = (PageFormat.A4, Orientation.Portrait, true);
            (page.PageWidth, page.PageHeight) = (Unit.FromCentimeter(21), Unit.FromCentimeter(29.7));
            (page.LeftMargin, page.RightMargin, page.TopMargin, page.BottomMargin) = (Cm(Side), Cm(Side), Cm(1.9), Cm(1.7));
            (page.HeaderDistance, page.FooterDistance) = (Cm(0.9), Cm(0.8));

            RunningHead(section.Headers.Primary);
            if (quote.IsDraft)
            {
                DraftLine(section.Headers.FirstPage.AddParagraph());
            }

            Foot(section.Footers.Primary);
            Foot(section.Footers.FirstPage);

            Head(section);
            Customer(section);
            Lines(section);
            Totals(section);
            Terms(section);
            Approval(section);

            var renderer = new PdfDocumentRenderer { Document = document, Language = "tr-TR" };
            renderer.RenderDocument();
            if (quote.IsDraft)
            {
                foreach (var drawn in renderer.PdfDocument.Pages.Cast<PdfPage>())
                {
                    Watermark(drawn);
                }
            }

            using var file = new MemoryStream();
            renderer.PdfDocument.Save(file, closeStream: false);
            return file.ToArray();
        }

        // ---- the parts of the page, from its top down

        private void RunningHead(HeaderFooter header)
        {
            var line = header.AddParagraph();
            (line.Format.Font.Size, line.Format.Font.Color) = (8, Quiet);
            line.Format.Borders.Bottom = new Border { Width = 0.5, Color = Rule };
            line.Format.Borders.DistanceFromBottom = Unit.FromMillimeter(1);
            line.Format.TabStops.AddTabStop(Cm(PageWidth), TabAlignment.Right);
            if (quote.IsDraft)
            {
                line.AddFormattedText(DraftMark, TextFormat.Bold).Color = Draft;
                line.AddText(" · ");
            }

            Write(line, Short(quote.Company.Name, 70), PageWidth * 0.6, 8);
            line.AddTab();
            line.AddText($"Teklif {Title}");
        }

        private static void DraftLine(Paragraph line)
        {
            (line.Format.Font.Size, line.Format.Font.Color, line.Format.Alignment) = (8, Draft, ParagraphAlignment.Center);
            line.AddFormattedText(DraftMark, TextFormat.Bold);
            line.AddText(" · Bu belge teklif yerine geçmez.");
        }

        private void Foot(HeaderFooter footer)
        {
            var line = footer.AddParagraph();
            (line.Format.Font.Size, line.Format.Font.Color) = (8, Quiet);
            line.Format.TabStops.AddTabStop(Cm(PageWidth), TabAlignment.Right);
            line.AddText(Title);
            line.AddTab();
            line.AddText("Sayfa ");
            line.AddPageField();
            line.AddText(" / ");
            line.AddNumPagesField();
        }

        private void Head(Section section)
        {
            const double right = 6.2;
            var table = Frame(section, PageWidth - right, right);
            var row = table.AddRow();
            row.VerticalAlignment = VerticalAlignment.Top;
            var company = row.Cells[0];
            if (Logo() is { } logo)
            {
                var picture = company.AddParagraph().AddImage(logo.Source);
                picture.LockAspectRatio = true;
                if (logo.Wide)
                {
                    picture.Width = Cm(LogoWidth);
                }
                else
                {
                    picture.Height = Cm(LogoHeight);
                }
            }

            const double width = PageWidth - right - 0.5;
            var name = company.AddParagraph();
            (name.Format.Font.Bold, name.Format.Font.Size) = (true, 12);
            name.Format.SpaceBefore = Unit.FromMillimeter(1);
            Write(name, quote.Company.Name, width, 12, bold: true);
            CompanyProfile of = quote.Company;
            Small(company, FewLines(of.Address), width);
            Small(company, Joined("  ·  ", of.Phone is { } phone ? $"Tel: {phone}" : null, of.Email, of.Website), width);
            Small(company, of.TaxOffice is null && of.TaxNumber is null ? null : $"Vergi dairesi / no: {Joined(" / ", of.TaxOffice, of.TaxNumber)}", width);

            var title = row.Cells[1].AddParagraph("TEKLİF");
            (title.Format.Font.Size, title.Format.Font.Bold, title.Format.Alignment) = (18, true, ParagraphAlignment.Right);
            title.Format.SpaceAfter = Unit.FromMillimeter(1);
            foreach (var (label, text) in new[] { ("Teklif no", Title), ("Tarih", Day(quote.QuoteDate)), ("Geçerlilik", Day(quote.ValidUntil)) })
            {
                var line = row.Cells[1].AddParagraph();
                line.Format.Alignment = ParagraphAlignment.Right;
                line.AddFormattedText($"{label}:  ").Color = Quiet;
                line.AddFormattedText(text, TextFormat.Bold);
            }
        }

        private void Customer(Section section)
        {
            Gap(section, 4);
            var table = Frame(section, PageWidth);
            table.Borders.Top = new Border { Width = 0.75, Color = Rule };
            table.Borders.Bottom = new Border { Width = 0.75, Color = Rule };
            table.BottomPadding = Unit.FromMillimeter(1.5);
            var cell = table.AddRow().Cells[0];
            const double width = PageWidth - 0.4;
            Label(cell.AddParagraph(), "Müşteri").Format.SpaceBefore = Unit.FromMillimeter(1.5);
            var name = cell.AddParagraph();
            (name.Format.Font.Bold, name.Format.Font.Size) = (true, 11);
            Write(name, quote.CustomerTitle, width, 11, bold: true);
            Small(cell, FewLines(quote.CustomerAddress), width);
            Fact("İlgili kişi", quote.ContactName);
            Fact("Konu", quote.Subject);

            void Fact(string label, string? text)
            {
                if (text is null)
                {
                    return;
                }

                var line = cell.AddParagraph();
                line.Format.SpaceBefore = Unit.FromMillimeter(0.5);
                line.AddFormattedText($"{label}: ").Color = Quiet;
                Write(line, text, width, BaseSize);
            }
        }

        private void Lines(Section section)
        {
            Gap(section, 3);
            var columns = Columns();
            var table = Frame(section, [.. columns.Select(c => c.Width)]);
            (table.Format.Font.Size, table.Borders.Width, table.Borders.Color) = (TableSize, 0.4, Rule);
            (table.TopPadding, table.BottomPadding) = (Unit.FromMillimeter(0.7), Unit.FromMillimeter(0.7));

            var head = table.AddRow();
            (head.HeadingFormat, head.Shading.Color, head.VerticalAlignment, head.Format.Font.Bold) = (true, Shade, VerticalAlignment.Center, true);
            for (var i = 0; i < columns.Count; i++)
            {
                var cell = head.Cells[i].AddParagraph();
                cell.Format.Alignment = columns[i].Alignment;
                Write(cell, columns[i].Title, columns[i].Width - (2 * CellPadding), TableSize, bold: true);
            }

            if (quote.Lines.Count == 0)
            {
                var none = table.AddRow();
                none.Cells[0].MergeRight = columns.Count - 1;
                none.Cells[0].AddParagraph("Henüz satır yok.");
            }

            var number = 0;
            for (var i = 0; i < quote.Lines.Count; i++)
            {
                var line = quote.Lines[i];
                number += line.IsAlternative ? 0 : 1;
                var row = table.AddRow();
                row.VerticalAlignment = VerticalAlignment.Top;
                if (line.IsAlternative)
                {
                    row.Format.Font.Color = Quiet;
                }
                else if (i + 1 < quote.Lines.Count && quote.Lines[i + 1] is { IsAlternative: true } next
                    && line.Description.Length <= KeptDescription && next.Description.Length <= KeptDescription)
                {
                    row.KeepWith = 1;
                }

                for (var c = 0; c < columns.Count; c++)
                {
                    var column = columns[c];
                    if (c == DescriptionAt && line.IsAlternative)
                    {
                        row.Cells[c].AddParagraph().AddFormattedText("Alternatif", TextFormat.Bold);
                    }

                    var text = row.Cells[c].AddParagraph();
                    text.Format.Alignment = column.Alignment;
                    Write(text, c == 0 ? line.IsAlternative ? null : number.ToString(CultureInfo.InvariantCulture) : OneLine(column.Text(line)), column.Width - (2 * CellPadding), TableSize);
                }
            }

            if (quote.Lines.Any(l => l.IsAlternative))
            {
                Remark(section, AlternativesNote);
            }

            if (quote.Lines.Any(l => l is { NetPrice: null, IsAlternative: false }))
            {
                Remark(section, "Fiyatı yazılmamış kalemler toplama dahil değildir.");
            }
        }

        private const int DescriptionAt = 2;

        /// <summary>They fill the width of the page; what the discount's columns take, the wide texts give.</summary>
        private List<Column> Columns()
        {
            var discount = quote.ShowDiscount;
            List<Column> columns =
            [
                new("Sıra", 0.75, ParagraphAlignment.Center, _ => null),
                new("Kod", discount ? 2 : 2.4, ParagraphAlignment.Left, l => l.Code),
                new("Açıklama", 0, ParagraphAlignment.Left, l => l.Description),
                new("Marka", WidestWord(l => l.BrandName, 1.4, 1.9), ParagraphAlignment.Left, l => l.BrandName),
                new("Miktar", 1.25, ParagraphAlignment.Right, l => Quantity(l.Quantity)),
                new("Birim", WidestWord(l => l.UnitName, 1.1, 1.5), ParagraphAlignment.Left, l => l.UnitName),
                new("Birim fiyat", 1.95, ParagraphAlignment.Right, l => (l.ListPrice ?? l.NetPrice) is { } price ? Price(price, l.Currency) : "—"),
            ];
            if (discount)
            {
                columns.Add(new("İsk. %", 0.85, ParagraphAlignment.Right, l => l.DiscountPercent is { } percent && percent != 0m ? percent.ToString("0.##", Numbers) : "—"));
                columns.Add(new("Net fiyat", 2.1, ParagraphAlignment.Right, l => l.NetPrice is { } net ? Price(net, l.Currency) : "—"));
            }

            columns.Add(new("KDV %", 0.85, ParagraphAlignment.Right, l => l.VatRate.ToString("0.##", Numbers)));
            columns.Add(new("Tutar", 2.15, ParagraphAlignment.Right, l => l.NetPrice is { } net ? Amount(QuoteMath.LineAmount(l.Quantity, net), l.Currency) : "—"));
            columns.Add(new("Teslim", 1.4, ParagraphAlignment.Left, l => l.DeliveryNote));
            columns[DescriptionAt] = columns[DescriptionAt] with { Width = PageWidth - columns.Sum(c => c.Width) };
            return columns;
        }

        /// <summary>A column as wide as its longest word, within limits: a brand or a unit cut in the middle reads like a mistake.</summary>
        private double WidestWord(Func<QuotePdfLine, string?> text, double least, double most)
        {
            var font = new XFont(QuotePdfFonts.Family, TableSize, XFontStyleEx.Regular);
            var widest = quote.Lines.SelectMany(l => Words(text(l))).Distinct(StringComparer.Ordinal).Select(word => measure.MeasureString(word, font).Width).DefaultIfEmpty().Max();
            return Math.Clamp(Unit.FromPoint(widest + CutMargin + 0.1).Centimeter + (2 * CellPadding), least, most);
        }

        private void Totals(Section section)
        {
            var totals = QuoteMath.Totals(quote.Lines.Select(l => new QuoteAmountLine(l.Quantity, l.ListPrice, l.NetPrice, l.Currency, l.VatRate, l.IsAlternative)));
            const double label = 4.2, amount = 5;
            foreach (var total in totals)
            {
                Gap(section, 3);
                var table = Frame(section, label, amount);
                table.Rows.LeftIndent = Cm(PageWidth - label - amount);
                Row("Ara toplam", total.Gross);
                if (total.Discount != 0m)
                {
                    Row("İskonto", -total.Discount);
                    Row("KDV matrahı", total.Base);
                }

                foreach (var vat in total.Vat)
                {
                    Row($"KDV {Percent(vat.Rate)}", vat.Amount);
                }

                var grand = Row("Genel toplam", total.Grand);
                (grand.Format.Font.Bold, grand.Format.Font.Size, grand.Shading.Color) = (true, 10, Shade);
                grand.Borders.Top = new Border { Width = 0.75, Color = Quiet };
                if (table.Rows.Count <= KeptTotals)
                {
                    table.Rows[0].KeepWith = table.Rows.Count - 1;
                }

                Row Row(string name, decimal value)
                {
                    var row = table.AddRow();
                    row.Cells[0].AddParagraph(name);
                    var text = row.Cells[1].AddParagraph();
                    text.Format.Alignment = ParagraphAlignment.Right;
                    Write(text, Amount(value, total.Currency), amount - 0.3, 10, bold: true);
                    return row;
                }
            }

            if (totals.Count > 1)
            {
                Remark(section, "Para birimleri ayrı ayrı toplanmıştır.", ParagraphAlignment.Right);
            }
        }

        private void Terms(Section section)
        {
            Gap(section, 3);
            foreach (var (label, text) in new[]
            {
                ("Ödeme", quote.PaymentTerms), ("Teslim", quote.DeliveryTerms), ("Notlar", quote.Notes), ("Genel koşullar", quote.GeneralTerms), ("Banka bilgileri", quote.BankDetails),
            })
            {
                if (text is null)
                {
                    continue;
                }

                var title = Label(section.AddParagraph(), label);
                (title.Format.SpaceBefore, title.Format.KeepWithNext) = (Unit.FromMillimeter(2), true);
                Write(section.AddParagraph(), text, PageWidth, BaseSize);
            }
        }

        /// <summary>Who wrote it and the box the customer signs in, together on one page.</summary>
        private void Approval(Section section)
        {
            Gap(section, 5);
            var table = Frame(section, 5.6, 4.6, 3.2, PageWidth - 13.4);
            var head = table.AddRow();
            head.KeepWith = 1;
            head.Cells[1].MergeRight = 2;
            Label(head.Cells[0].AddParagraph(), "Hazırlayan");
            Label(head.Cells[1].AddParagraph(), "Müşteri onayı");
            var box = table.AddRow();
            (box.Height, box.HeightRule) = (Cm(2.2), RowHeightRule.AtLeast);
            Write(box.Cells[0].AddParagraph(), quote.PreparedBy ?? "—", 5.2, BaseSize);
            foreach (var (at, label) in new[] { (1, "Ad Soyad"), (2, "Tarih"), (3, "Kaşe / İmza") })
            {
                box.Cells[at].Borders.Width = 0.5;
                box.Cells[at].Borders.Color = Rule;
                var text = box.Cells[at].AddParagraph(label);
                (text.Format.Font.Size, text.Format.Font.Color) = (7.5, Quiet);
            }
        }

        private static void Watermark(PdfPage page)
        {
            using var draw = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var middle = new XPoint(page.Width.Point / 2, page.Height.Point / 2);
            draw.RotateAtTransform(-52, middle);
            draw.DrawString(
                DraftMark, new XFont(QuotePdfFonts.Family, 120, XFontStyleEx.Bold), new XSolidBrush(XColor.FromArgb(36, 190, 30, 30)), middle, XStringFormats.Center);
        }

        // ---- pieces

        /// <summary>
        /// The logo as the library takes it. Only its header was checked when it was saved: one that cannot be drawn is left out, the
        /// quote goes out with the name alone.
        /// </summary>
        private (string Source, bool Wide)? Logo()
        {
            if (logoContent is null || QuotePdfLogo.Size(logoContent) is not { } size)
            {
                return null;
            }

            HasLogo = true;
            return ("base64:" + Convert.ToBase64String(logoContent), size.Width / size.Height > LogoWidth / LogoHeight);
        }

        private static Table Frame(Section section, params double[] widths)
        {
            var table = section.AddTable();
            (table.LeftPadding, table.RightPadding) = (Cm(CellPadding), Cm(CellPadding));
            table.Rows.LeftIndent = 0; // Not the same as leaving it: the library would pull the border out of the margin.
            foreach (var width in widths)
            {
                table.AddColumn(Cm(width));
            }

            return table;
        }

        private static void Gap(Section section, double millimetres)
        {
            var gap = section.AddParagraph();
            (gap.Format.LineSpacingRule, gap.Format.LineSpacing) = (LineSpacingRule.Exactly, Unit.FromMillimeter(millimetres));
        }

        private static Paragraph Label(Paragraph paragraph, string text)
        {
            (paragraph.Format.Font.Size, paragraph.Format.Font.Color, paragraph.Format.Font.Bold) = (7.5, Quiet, true);
            paragraph.AddText(text);
            return paragraph;
        }

        private static void Remark(Section section, string text, ParagraphAlignment alignment = ParagraphAlignment.Left)
        {
            var remark = section.AddParagraph(text);
            (remark.Format.Font.Size, remark.Format.Font.Color, remark.Format.Alignment, remark.Format.SpaceBefore) = (7.5, Quiet, alignment, Unit.FromMillimeter(1));
        }

        private void Small(Cell cell, string? text, double width)
        {
            if (!string.IsNullOrEmpty(text))
            {
                var line = cell.AddParagraph();
                line.Format.Font.Size = 8;
                Write(line, text, width, 8);
            }
        }

        /// <summary>
        /// The text with its own line ends. The library breaks a line only at a space or a hyphen, so a word wider than the place
        /// (a code, an address of the web) is cut here; it would run over its neighbours.
        /// </summary>
        private void Write(Paragraph into, string? text, double centimetres, double size, bool bold = false)
        {
            var font = new XFont(QuotePdfFonts.Family, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
            var width = Cm(centimetres).Point - CutMargin;
            var lines = LinesOf(text);
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    into.AddLineBreak();
                }

                var words = Words(lines[i]);
                for (var w = 0; w < words.Length; w++)
                {
                    if (w > 0)
                    {
                        into.AddText(" "); // AddSpace would be laid out as a word and could begin the next line.
                    }

                    var rest = words[w];
                    while (Fitting(rest, font, width) is var fits && fits < rest.Length)
                    {
                        into.AddText(rest[..fits]);
                        into.AddLineBreak();
                        rest = rest[fits..];
                    }

                    into.AddText(rest);
                }
            }
        }

        private static string[] Words(string? text) =>
            new string([.. (text ?? string.Empty).Where(c => char.IsWhiteSpace(c) || !char.IsControl(c))]).Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        /// <summary>How many of the letters fit, at least one; a pair that is one sign stays together.</summary>
        private int Fitting(string word, XFont font, double width)
        {
            if (measure.MeasureString(word, font).Width <= width)
            {
                return word.Length;
            }

            var (fits, beyond) = (0, word.Length);
            while (beyond - fits > 1)
            {
                var half = (fits + beyond) / 2;
                (fits, beyond) = measure.MeasureString(word[..half], font).Width <= width ? (half, beyond) : (fits, half);
            }

            return fits > 1 && char.IsHighSurrogate(word[fits - 1]) ? fits - 1
                : fits > 0 && !char.IsHighSurrogate(word[fits - 1]) ? fits
                : Math.Min(word.Length, char.IsHighSurrogate(word[0]) ? 2 : 1);
        }

        private static string? FewLines(string? address) =>
            address is not null && LinesOf(address) is { Length: > AddressLines } lines
                ? string.Join('\n', [.. lines[..(AddressLines - 1)], string.Join(", ", lines[(AddressLines - 1)..].Where(line => !string.IsNullOrWhiteSpace(line)))])
                : address;

        private static string OneLine(string? text) => string.Join(' ', LinesOf(text));

        /// <summary>A vertical tab is a line break too: Word copies its own (Shift+Enter) as one.</summary>
        private static string[] LinesOf(string? text) => (text ?? string.Empty).Replace('\v', '\n').ReplaceLineEndings("\n").Split('\n');

        private static string Short(string text, int length) => text.Length <= length ? text : text[..length] + "…";

        private static string Joined(string separator, params string?[] parts) => string.Join(separator, parts.Where(p => !string.IsNullOrEmpty(p)));

        private static Unit Cm(double centimetres) => Unit.FromCentimeter(centimetres);
    }
}
