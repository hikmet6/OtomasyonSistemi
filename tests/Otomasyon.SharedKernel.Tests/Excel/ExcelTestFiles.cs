using ClosedXML.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

/// <summary>Small workbooks for the reader tests, written with ClosedXML directly so each cell type can be chosen.</summary>
internal static class ExcelTestFiles
{
    /// <summary>A workbook whose first sheet is filled by <paramref name="fill"/>.</summary>
    public static MemoryStream Make(Action<IXLWorksheet> fill, Action<XLWorkbook>? more = null)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Veri");
        fill(sheet);
        more?.Invoke(workbook);
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    /// <summary>A workbook with <paramref name="rows"/> as text cells, the first row being the header.</summary>
    public static MemoryStream Text(params string[][] rows) => Make(sheet =>
    {
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                if (rows[r][c].Length > 0)
                {
                    sheet.Cell(r + 1, c + 1).Value = rows[r][c];
                }
            }
        }
    });
}
