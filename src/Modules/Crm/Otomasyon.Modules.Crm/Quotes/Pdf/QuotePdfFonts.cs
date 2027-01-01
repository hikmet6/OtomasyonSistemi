using System.Reflection;
using PdfSharp.Fonts;

namespace Otomasyon.Modules.Crm.Quotes.Pdf;

/// <summary>
/// The embedded Noto Sans for every font the library asks for, its own fallbacks included: nothing is looked up on the computer, so a
/// PDF is the same on Windows and on the Ubuntu server.
/// </summary>
internal sealed class QuotePdfFonts : IFontResolver
{
    public const string Family = "Noto Sans";

    private const string Regular = "NotoSans-Regular";
    private const string Bold = "NotoSans-Bold";

    private static readonly Lazy<bool> Installed = new(() =>
    {
        GlobalFontSettings.FontResolver = new QuotePdfFonts();
        return true;
    });

    private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal) { [Regular] = Read(Regular), [Bold] = Read(Bold) };

    /// <summary>Once per process: the library takes no other resolver after its first font.</summary>
    public static void Install() => _ = Installed.Value;

    public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new(bold ? Bold : Regular, mustSimulateBold: false, mustSimulateItalic: italic);

    public byte[] GetFont(string faceName) => files[faceName];

    private static byte[] Read(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"QuotePdf.{name}.ttf")
            ?? throw new InvalidOperationException($"{name} is not embedded.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
