using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>
/// The forms the search index looks identifiers up by (issue 08), tried in this order: barcode, internal code,
/// alternative code. Upper case never depends on the culture (<see cref="CodeNormalizer"/>).
/// </summary>
internal static class IdentifierKeys
{
    /// <summary>A barcode as written, trimmed, upper case: barcodes are unique without case (ProductWriter).</summary>
    public static string Barcode(string? text) => string.Concat((text ?? string.Empty).Trim().Select(CodeNormalizer.Upper));

    /// <summary>An internal code without its hyphen: <c>RSB-000001</c>, <c>rsb000001</c> and <c>rsb 000001</c> read alike.</summary>
    public static string InternalCode(string? text) => CodeNormalizer.Normalize(text);

    /// <summary>An alternative code as the catalog stores it (<c>ProductAltCode.NormalizedCode</c>).</summary>
    public static string AltCode(string? text) => CodeNormalizer.Normalize(text);

    /// <summary>A bin label (<c>B:MAGAZA:AB01</c>); the catalog only reads its shape, the bin is resolved by Inventory.</summary>
    public static bool TryBinLabel(string? text, out string branchCode, out string binCode) =>
        BinLabel.TryParse(text, out branchCode, out binCode);
}
