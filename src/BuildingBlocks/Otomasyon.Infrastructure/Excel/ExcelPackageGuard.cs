using System.IO.Compression;
using System.Xml;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>
/// What an uploaded workbook may contain, checked on its zip parts before <see cref="ExcelSheetReader"/> lets ClosedXML open it;
/// the refusals are the reader's messages.
/// </summary>
internal static class ExcelPackageGuard
{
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
    public static string? Inspect(Stream stream, List<string> warnings)
    {
        stream.Position = 0;
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.GetEntry(ContentTypesPart) is not { } typesEntry || zip.GetEntry("xl/workbook.xml") is null)
            {
                return ExcelSheetReader.NotExcel;
            }

            var unpacked = 0L;
            ContentTypes types;
            using (var part = new CountingStream(typesEntry.Open(), MaxContentTypesBytes))
            {
                types = ContentTypes.Read(part);
                if (types.MacroEnabled)
                {
                    return ExcelSheetReader.Macro;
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
                    return ExcelSheetReader.Macro;
                }

                if (name == ContentTypesPart)
                {
                    continue;
                }

                if (unpacked + entry.Length > ExcelLimits.MaxUnpackedBytes)
                {
                    return ExcelSheetReader.TooLargeUnpacked;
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
                        return ExcelSheetReader.TooManyRows;
                    }

                    cells += partCells;
                    if (cells > ExcelLimits.MaxCells)
                    {
                        return ExcelSheetReader.TooManyCells;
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
            return ExcelSheetReader.TooLargeUnpacked;
        }
        catch (Exception exception) when (exception is InvalidDataException or XmlException or IOException or NotSupportedException)
        {
            return ExcelSheetReader.NotExcel;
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
