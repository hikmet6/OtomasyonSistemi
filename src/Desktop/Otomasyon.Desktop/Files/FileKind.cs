using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Files;

/// <summary>What sort of file it is, for the window of Windows that asks for a place.</summary>
/// <param name="Words">For the person.</param>
/// <param name="Extension">With its dot; ".*" for a file nothing is known about.</param>
internal sealed record FileKind(string Words, string Extension)
{
    public const string PdfType = "application/pdf";

    public static FileKind Of(string contentType) => contentType switch
    {
        ExcelFile.ContentType => new(FileTexts.Excel, ".xlsx"),
        PdfType => new(FileTexts.Pdf, ".pdf"),
        _ => new(FileTexts.AnyFile, ".*"),
    };
}
