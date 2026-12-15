using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using ClosedXML.Excel;
using Otomasyon.SharedKernel;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>One data row of a sheet, its cells as trimmed text, addressed by the expected column header.</summary>
public sealed class ExcelRow
{
    private readonly ExcelSheet sheet;
    private readonly string[] values;
    private readonly bool[]? numbers;

    internal ExcelRow(
        ExcelSheet sheet, int number, string[] values, IReadOnlyList<string> original, IReadOnlyList<ExcelCellIssue> issues, bool[]? numbers = null)
    {
        this.sheet = sheet;
        this.values = values;
        this.numbers = numbers;
        Number = number;
        Original = original;
        Issues = issues;
    }

    /// <summary>The row number Excel shows (the header row counts).</summary>
    public int Number { get; }

    /// <summary>Every cell of the row under the file's own headers, in file order: the error report repeats them.</summary>
    public IReadOnlyList<string> Original { get; }

    /// <summary>Problems the reader found in the row's cells (a formula without a value, a cell too long, an error value).</summary>
    public IReadOnlyList<ExcelCellIssue> Issues { get; }

    /// <summary>The cell under <paramref name="header"/>; an empty text when the column is missing or the cell is blank.</summary>
    public string this[string header] => sheet.IndexOf(header) is { } index ? values[index] : string.Empty;

    /// <summary>Whether the cell under <paramref name="header"/> holds something.</summary>
    public bool Has(string header) => this[header].Length > 0;

    /// <summary>
    /// Whether the cell under <paramref name="header"/> was a number cell (its text is then the number written invariantly,
    /// <c>1.234</c> for 1,234). Text cells, cells of a missing column and rows made in code answer false.
    /// </summary>
    public bool IsNumber(string header) => numbers is not null && sheet.IndexOf(header) is { } index && numbers[index];

    /// <summary>A row made in code (tests, a template splitting a cell); <paramref name="cells"/> maps header to value.</summary>
    public static ExcelRow Create(int number, IReadOnlyDictionary<string, string> cells)
    {
        var columns = cells.Keys.Select(header => new ExcelColumn(header)).ToList();
        var sheet = new ExcelSheet(columns, [.. cells.Keys], [], null) { Present = new HashSet<string>(cells.Keys, StringComparer.Ordinal) };
        var row = new ExcelRow(sheet, number, [.. cells.Values], [.. cells.Values], []);
        sheet.Rows = [row];
        return row;
    }
}

/// <summary>A problem the reader found in one cell.</summary>
public sealed record ExcelCellIssue(string Column, string Message);

/// <summary>What <see cref="ExcelSheetReader"/> read: a file error, or the rows with any warnings.</summary>
public sealed class ExcelSheet
{
    private readonly Dictionary<string, int> indexByFolded;

    internal ExcelSheet(IReadOnlyList<ExcelColumn> columns, IReadOnlyList<string> fileHeaders, IReadOnlyList<string> warnings, string? error)
    {
        Columns = columns;
        FileHeaders = fileHeaders;
        Warnings = warnings;
        Error = error;
        indexByFolded = ExcelSheetReader.HeaderIndex(columns);
    }

    /// <summary>A Turkish message when the file cannot be used at all; the rows are empty then.</summary>
    public string? Error { get; }

    /// <summary>Things the user should know that do not stop the import (an unknown column, a second sheet, merged cells).</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The expected columns, in the order they were asked for.</summary>
    public IReadOnlyList<ExcelColumn> Columns { get; }

    /// <summary>The headers the file itself carries, in file order (the error report repeats them).</summary>
    public IReadOnlyList<string> FileHeaders { get; }

    /// <summary>Data rows in file order; blank rows are skipped.</summary>
    public IReadOnlyList<ExcelRow> Rows { get; internal set; } = [];

    /// <summary>Which expected columns the file carries.</summary>
    public IReadOnlySet<string> Present { get; internal set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Expected column → the header the file carries for it (its own header or an alias, as written).</summary>
    public IReadOnlyDictionary<string, string> WrittenHeaders { get; internal set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Whether the file carries the expected column <paramref name="header"/>.</summary>
    public bool HasColumn(string header) => Present.Contains(header);

    /// <summary>
    /// A column as the user knows it (review 14, platform M2): the file's own header when it is an alias, with the
    /// template's header after it ("Ürün Adı (Tam kod)"); the template's header when the file wrote that (in any case) or
    /// has no such column. Error tables and the error report name columns this way.
    /// </summary>
    public string ColumnAsWritten(string column) =>
        column.Length > 0 && WrittenHeaders.TryGetValue(column, out var written) && SearchText.Fold(written) != SearchText.Fold(column)
            ? $"{written} ({column})"
            : column;

    internal int? IndexOf(string header) =>
        indexByFolded.TryGetValue(SearchText.Fold(header), out var index) ? index : null;

    internal static ExcelSheet Failed(string error) => new([], [], [], error);
}

/// <summary>
/// Reads the first sheet of an <c>.xlsx</c> file into text rows (issue 13). The first non-blank row is the header;
/// columns are matched by folded header or alias (<see cref="ExcelColumn.Aliases"/>), in any order; an unknown column is a
/// warning, a missing required column or two headers of one column a file error. Numbers come back without a trailing <c>.0</c>, dates as <c>yyyy-MM-dd</c>, booleans as <c>Evet</c>/<c>Hayır</c>;
/// a formula is read from its stored value. Cells are trimmed; line breaks become blanks and control characters go.
/// Before ClosedXML opens the file, its zip parts are unpacked once with a size cap and the worksheets' rows counted, so a
/// zip bomb or a huge sheet is refused before it is loaded; macro-enabled files are refused, external links never opened.
/// </summary>
public static class ExcelSheetReader
{
    public const string NotExcel = "Dosya Excel (.xlsx) biçiminde değil.";
    public const string TooLarge = Otomasyon.SharedKernel.Excel.ImportTexts.FileTooLarge;
    public const string TooManyRows = "Dosyada en çok 100.000 veri satırı olabilir; dosyayı bölün.";
    public const string NoDataRows = "Dosyada veri satırı yok.";
    public const string Macro = "Makro içeren dosya kabul edilmez; dosyayı Excel Çalışma Kitabı (.xlsx) olarak kaydedin.";
    public const string TooLargeUnpacked = "Dosyanın açılmış boyutu çok büyük; dosyayı bölün.";
    public const string DateInCodeColumn = "Excel bu kodu tarihe çevirmiş ({0}); hücreyi Metin biçimine alıp kodu yeniden yazın.";
    public const string HiddenSheet = "Okunan ilk sayfa ({0}) gizli; gizli sayfanın satırları okundu.";
    public const string TooManyCells =
        "Dosyada çok fazla hücre var (en çok 2.000.000); boş ama biçimlendirilmiş satır ve sütunları silin ya da dosyayı bölün.";

    /// <summary>
    /// Folded header → column index: every column's own header, then its aliases (issue 14). The first column to claim a
    /// folded text keeps it.
    /// </summary>
    internal static Dictionary<string, int> HeaderIndex(IReadOnlyList<ExcelColumn> columns)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < columns.Count; i++)
        {
            index.TryAdd(SearchText.Fold(columns[i].Header), i);
        }

        for (var i = 0; i < columns.Count; i++)
        {
            foreach (var alias in columns[i].Aliases)
            {
                index.TryAdd(SearchText.Fold(alias), i);
            }
        }

        return index;
    }

    /// <summary>Reads <paramref name="stream"/> (seekable) against <paramref name="columns"/>.</summary>
    public static ExcelSheet Read(Stream stream, IReadOnlyList<ExcelColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.Length > ExcelLimits.MaxFileBytes)
        {
            return ExcelSheet.Failed(TooLarge);
        }

        var warnings = new List<string>();
        var inspection = Inspect(stream, warnings);
        if (inspection is not null)
        {
            return ExcelSheet.Failed(inspection);
        }

        stream.Position = 0;
        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(stream);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return ExcelSheet.Failed(NotExcel);
        }

        using (workbook)
        {
            return Read(workbook, columns, warnings);
        }
    }

    private static ExcelSheet Read(XLWorkbook workbook, IReadOnlyList<ExcelColumn> columns, List<string> warnings)
    {
        if (workbook.Worksheets.Count == 0)
        {
            return ExcelSheet.Failed(NotExcel);
        }

        var sheet = workbook.Worksheet(1);
        if (sheet.Visibility != XLWorksheetVisibility.Visible)
        {
            warnings.Add(string.Format(CultureInfo.InvariantCulture, HiddenSheet, sheet.Name));
        }

        if (workbook.Worksheets.Skip(1).Any(other => other.Name != ExcelLimits.GuideSheet))
        {
            warnings.Add($"Dosyada birden çok sayfa var; yalnız ilk sayfa ({sheet.Name}) okundu.");
        }

        var headerRow = sheet.FirstRowUsed(XLCellsUsedOptions.Contents);
        if (headerRow is null)
        {
            return ExcelSheet.Failed(NoDataRows);
        }

        // Header cells: column number → folded header.
        var headerCells = headerRow.CellsUsed(XLCellsUsedOptions.Contents)
            .Select(cell => (Column: cell.Address.ColumnNumber, Text: Clean(CellText(cell, out _, out _))))
            .Where(cell => cell.Text.Length > 0)
            .ToList();

        var duplicate = headerCells.GroupBy(cell => SearchText.Fold(cell.Text), StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            return ExcelSheet.Failed($"Sütun başlığı iki kez yazılmış: {duplicate.First().Text}. Her sütun bir kez olmalı.");
        }

        var expected = HeaderIndex(columns);
        var map = new Dictionary<int, int>();
        var present = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var named = new Dictionary<int, string>();
        foreach (var (column, text) in headerCells)
        {
            if (expected.TryGetValue(SearchText.Fold(text), out var index))
            {
                // Issue 14: a header and an alias of one column (Stok and Miktar) are never both read; neither is guessed.
                if (named.TryGetValue(index, out var first))
                {
                    return ExcelSheet.Failed($"İki sütun aynı alanı gösteriyor: {first}, {text}. Birini silin.");
                }

                named[index] = text;
                map[column] = index;
                present.Add(columns[index].Header);
            }
            else
            {
                unknown.Add(text);
            }
        }

        // Review 14, platform M2: the headers that would have been read too, so a misspelt "Ürün Adı" is recognisable.
        var missing = columns.Where(column => column.Required && !present.Contains(column.Header))
            .Select(column => column.Aliases.Count > 0 ? $"{column.Header} (ya da {string.Join(", ", column.Aliases)})" : column.Header)
            .ToList();
        if (missing.Count > 0)
        {
            return ExcelSheet.Failed($"Gerekli sütun yok: {string.Join(", ", missing)}. İlk dolu satır sütun başlıkları olmalı.");
        }

        if (unknown.Count > 0)
        {
            warnings.Add($"Tanınmayan sütun yok sayıldı: {string.Join(", ", unknown)}.");
        }

        if (sheet.MergedRanges.Any())
        {
            warnings.Add("Dosyada birleştirilmiş hücreler var; birleştirilmiş alanın yalnız ilk hücresi okunur.");
        }

        var fileColumns = headerCells.Select(cell => cell.Column).ToList();
        var result = new ExcelSheet(columns, [.. headerCells.Select(cell => cell.Text)], warnings, null)
        {
            Present = present,
            WrittenHeaders = named.ToDictionary(pair => columns[pair.Key].Header, pair => pair.Value, StringComparer.Ordinal),
        };
        var rows = new List<ExcelRow>();
        var headerNumber = headerRow.RowNumber();
        foreach (var row in sheet.RowsUsed(XLCellsUsedOptions.Contents))
        {
            if (row.RowNumber() <= headerNumber)
            {
                continue;
            }

            var values = new string[columns.Count];
            var numbers = new bool[columns.Count];
            Array.Fill(values, string.Empty);
            var original = new Dictionary<int, string>();
            var issues = new List<ExcelCellIssue>();
            foreach (var cell in row.CellsUsed(XLCellsUsedOptions.Contents))
            {
                var columnNumber = cell.Address.ColumnNumber;
                var text = Clean(CellText(cell, out var problem, out var type));
                original[columnNumber] = text;
                if (!map.TryGetValue(columnNumber, out var index))
                {
                    continue;
                }

                var header = columns[index].Header;
                if (problem is not null)
                {
                    issues.Add(new ExcelCellIssue(header, problem));
                    continue;
                }

                if (text.Length > ExcelLimits.MaxCellLength)
                {
                    issues.Add(new ExcelCellIssue(header, $"Hücre {ExcelLimits.MaxCellLength} karakterden uzun ({text.Length})."));
                    continue;
                }

                if (type == XLDataType.DateTime && columns[index].Kind == ExcelColumnKind.Code)
                {
                    issues.Add(new ExcelCellIssue(header, string.Format(CultureInfo.InvariantCulture, DateInCodeColumn, text)));
                    continue;
                }

                values[index] = text;
                numbers[index] = type == XLDataType.Number;
            }

            if (issues.Count == 0 && values.All(value => value.Length == 0) && original.Values.All(value => value.Length == 0))
            {
                continue;
            }

            rows.Add(new ExcelRow(result, row.RowNumber(), values,
                [.. fileColumns.Select(column => original.GetValueOrDefault(column, string.Empty))], issues, numbers));
            if (rows.Count > ExcelLimits.MaxRows)
            {
                return ExcelSheet.Failed(TooManyRows);
            }
        }

        if (rows.Count == 0)
        {
            return ExcelSheet.Failed(NoDataRows);
        }

        result.Rows = rows;
        return result;
    }

    /// <summary>The cell as text, never recalculating a formula: a formula is read from its stored value.</summary>
    private static string CellText(IXLCell cell, out string? problem, out XLDataType type)
    {
        problem = null;
        type = XLDataType.Blank;
        XLCellValue value;
        if (cell.HasFormula)
        {
            value = cell.CachedValue;
            if (value.IsBlank)
            {
                problem = "Formül içeren hücre; değer olarak yapıştırın.";
                return string.Empty;
            }
        }
        else
        {
            value = cell.Value;
        }

        type = value.Type;
        switch (value.Type)
        {
            case XLDataType.Blank:
                return string.Empty;
            case XLDataType.Text:
                return value.GetText();
            case XLDataType.Number:
                return FormatNumber(value.GetNumber());
            case XLDataType.Boolean:
                return value.GetBoolean() ? "Evet" : "Hayır";
            case XLDataType.DateTime:
                var date = value.GetDateTime();
                return date.TimeOfDay == TimeSpan.Zero
                    ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            case XLDataType.TimeSpan:
                return value.GetTimeSpan().ToString("c", CultureInfo.InvariantCulture);
            case XLDataType.Error:
                problem = $"Hücrede hata değeri var ({ErrorText(value.GetError())}); düzeltip değer olarak yapıştırın.";
                return string.Empty;
            default:
                return string.Empty;
        }
    }

    private static string ErrorText(XLError error) => error switch
    {
        XLError.CellReference => "#REF!",
        XLError.DivisionByZero => "#DIV/0!",
        XLError.IncompatibleValue => "#VALUE!",
        XLError.NameNotRecognized => "#NAME?",
        XLError.NoValueAvailable => "#N/A",
        XLError.NullValue => "#NULL!",
        XLError.NumberInvalid => "#NUM!",
        _ => "#HATA",
    };

    /// <summary><c>6204</c> not <c>6204.0</c>; <c>1.5</c> with a dot (the value readers accept both separators).</summary>
    internal static string FormatNumber(double number)
    {
        if (Math.Abs(number) < 7.9e27)
        {
            return ((decimal)number).ToString(CultureInfo.InvariantCulture);
        }

        return number.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>Trims, turns line breaks and tabs into a blank and drops other control characters (<c>\0</c> included).</summary>
    internal static string Clean(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        var needsWork = false;
        foreach (var c in text)
        {
            if (char.IsControl(c))
            {
                needsWork = true;
                break;
            }
        }

        if (!needsWork)
        {
            return text.Trim();
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\r' or '\n' or '\t')
            {
                if (builder.Length > 0 && builder[^1] != ' ')
                {
                    builder.Append(' ');
                }
            }
            else if (!char.IsControl(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// Looks at the zip parts before ClosedXML loads them: not a zip, or no workbook part → not Excel; a VBA part or a
    /// macro-enabled content type → refused; every part is unpacked once with a running size cap (the shared strings with
    /// their own, lower one); every XML part is read with DTDs prohibited, and its rows and cells are counted while it
    /// streams by. External links are left closed (a warning only).
    /// <para>
    /// The caps go by what a part is, not by its name (review 13 fix round, NF-3): ClosedXML finds the sheets and the
    /// shared strings through the workbook's relationships, so a sheet stored as <c>xl/data/x.bin</c> is still a sheet.
    /// A part is XML by its name (<c>.xml</c>, <c>.rels</c>) or by its content type in <c>[Content_Types].xml</c>
    /// (<c>…+xml</c>); <c>&lt;row&gt;</c> and <c>&lt;c&gt;</c> are counted in every XML part, and the shared-string cap
    /// applies to a part whose content type is the shared strings' or whose root is <c>&lt;sst&gt;</c>.
    /// </para>
    /// </summary>
    private static string? Inspect(Stream stream, List<string> warnings)
    {
        stream.Position = 0;
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.GetEntry(ContentTypesPart) is not { } typesEntry || zip.GetEntry("xl/workbook.xml") is null)
            {
                return NotExcel;
            }

            var unpacked = 0L;
            ContentTypes types;
            using (var part = new CountingStream(typesEntry.Open(), MaxContentTypesBytes))
            {
                types = ContentTypes.Read(part);
                if (types.MacroEnabled)
                {
                    return Macro;
                }

                part.CopyTo(Stream.Null);
                unpacked += part.BytesRead;
            }

            var cells = 0L;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName;
                if (name.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
                {
                    return Macro;
                }

                if (name == ContentTypesPart)
                {
                    continue;
                }

                if (unpacked + entry.Length > ExcelLimits.MaxUnpackedBytes)
                {
                    return TooLargeUnpacked;
                }

                var type = types.Of(name);
                var cap = ExcelLimits.MaxUnpackedBytes - unpacked;
                if (name.Equals("xl/sharedStrings.xml", StringComparison.OrdinalIgnoreCase)
                    || (type?.Contains(".sharedStrings+xml", StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    cap = Math.Min(cap, ExcelLimits.MaxSharedStringBytes);
                }

                using var part = new CountingStream(entry.Open(), cap);
                if (IsXml(name, type))
                {
                    // DTDs prohibited, so an entity bomb anywhere is refused here, whatever ClosedXML or the OpenXml SDK
                    // would do with it; and the rows and cells counted, so a sheet under any name meets the caps.
                    var (rows, partCells) = Scan(part, ExcelLimits.MaxCells - cells);
                    if (rows > ExcelLimits.MaxRows + 1_000)
                    {
                        return TooManyRows;
                    }

                    cells += partCells;
                    if (cells > ExcelLimits.MaxCells)
                    {
                        return TooManyCells;
                    }
                }

                part.CopyTo(Stream.Null);
                unpacked += part.BytesRead;
            }

            if (zip.Entries.Any(entry => entry.FullName.StartsWith("xl/externalLinks/", StringComparison.Ordinal)))
            {
                warnings.Add("Dosyada başka dosyalara bağlantı var; bağlantılar açılmaz, hücrelerin kayıtlı değerleri okunur.");
            }

            return null;
        }
        catch (UnpackedTooLargeException)
        {
            return TooLargeUnpacked;
        }
        catch (Exception exception) when (exception is InvalidDataException or XmlException or IOException or NotSupportedException)
        {
            return NotExcel;
        }
    }

    private const string ContentTypesPart = "[Content_Types].xml";

    /// <summary>The content types list: one line per part, a few kB in a real workbook; the cap keeps its map small.</summary>
    private const long MaxContentTypesBytes = 4L * 1024 * 1024;

    private static readonly XmlReaderSettings SafeXml = new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, CloseInput = false,
    };

    /// <summary>An XML part by its name, or by a content type the package gives it (VML is not: Excel's VML is not always XML).</summary>
    private static bool IsXml(string name, string? type) =>
        name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)
        || (type is not null
            && (type.EndsWith("+xml", StringComparison.OrdinalIgnoreCase)
                || type.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
                || type.Equals("text/xml", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Reads an XML part through with DTDs prohibited and counts its rows and cells (<c>&lt;row&gt;</c>, <c>&lt;c&gt;</c>, in
    /// any namespace: a renamed namespace gains nothing); stops early once either is over its cap. A part whose root is
    /// <c>&lt;sst&gt;</c> is held to the shared-string cap from there on.
    /// </summary>
    private static (int Rows, long Cells) Scan(CountingStream part, long cellsLeft)
    {
        using var reader = XmlReader.Create(part, SafeXml);
        var rows = 0;
        var cells = 0L;
        var root = true;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (root)
            {
                root = false;
                if (reader.LocalName == "sst")
                {
                    part.Cap = Math.Min(part.Cap, ExcelLimits.MaxSharedStringBytes);
                }
            }

            if (reader.LocalName == "row")
            {
                rows++;
                if (rows > ExcelLimits.MaxRows + 1_000)
                {
                    break;
                }
            }
            else if (reader.LocalName == "c")
            {
                cells++;
                if (cells > cellsLeft)
                {
                    break;
                }
            }
        }

        return (rows, cells);
    }

    /// <summary>The package's <c>[Content_Types].xml</c>: the type of each part, and whether any type is macro-enabled.</summary>
    private sealed class ContentTypes
    {
        private readonly Dictionary<string, string> defaults = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> overrides = new(StringComparer.OrdinalIgnoreCase);

        public bool MacroEnabled { get; private set; }

        /// <summary>Streams the part (never held as one string) with DTDs prohibited.</summary>
        public static ContentTypes Read(Stream part)
        {
            var types = new ContentTypes();
            using var reader = XmlReader.Create(part, SafeXml);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.GetAttribute("ContentType") is not { } type)
                {
                    continue;
                }

                if (type.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase))
                {
                    types.MacroEnabled = true;
                    return types;
                }

                if (reader.LocalName == "Default" && reader.GetAttribute("Extension") is { } extension)
                {
                    types.defaults[extension] = type;
                }
                else if (reader.LocalName == "Override" && reader.GetAttribute("PartName") is { } partName)
                {
                    types.overrides[partName.TrimStart('/')] = type;
                }
            }

            return types;
        }

        /// <summary>The content type of a zip entry: its override, else its extension's default; null when the package gives none.</summary>
        public string? Of(string entryName)
        {
            if (overrides.TryGetValue(entryName, out var type))
            {
                return type;
            }

            var dot = entryName.LastIndexOf('.');
            return dot >= 0 && entryName.IndexOf('/', dot) < 0 && defaults.TryGetValue(entryName[(dot + 1)..], out type) ? type : null;
        }
    }

    private sealed class UnpackedTooLargeException : Exception;

    /// <summary>Counts the bytes read through it and stops at a cap, whatever size the zip entry claims.</summary>
    private sealed class CountingStream(Stream inner, long cap) : Stream
    {
        public long BytesRead { get; private set; }

        /// <summary>The cap; lowered while reading once the part shows what it is (a shared-strings root).</summary>
        public long Cap { get; set; } = cap;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            BytesRead += read;
            if (BytesRead > Cap)
            {
                throw new UnpackedTooLargeException();
            }

            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
