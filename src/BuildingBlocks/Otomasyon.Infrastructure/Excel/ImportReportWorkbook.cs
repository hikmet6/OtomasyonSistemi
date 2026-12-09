using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>
/// The error report file ("Hata raporunu indir"): every issue of a run, one line each, with the Excel row number, the
/// column and the reason, followed by the row's own cells under the file's headers, so the user can fix the rows there.
/// </summary>
public static class ImportReportWorkbook
{
    public static byte[] Build(string title, ExcelSheet sheet, IReadOnlyList<ImportIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(issues);

        List<ExcelColumn> columns =
        [
            new("Satır", ExcelColumnKind.Integer, Width: 8),
            new("Sütun", Width: 20),
            new("Neden", Width: 70),
            .. sheet.FileHeaders.Select(header => new ExcelColumn(header, ExcelColumnKind.Code)),
        ];

        var rows = sheet.Rows.ToDictionary(row => row.Number);
        using var builder = new ExcelBuilder();
        var writer = builder.AddSheet($"Hatalar - {title}", columns);
        foreach (var issue in issues.OrderBy(issue => issue.Row))
        {
            List<object?> values = [issue.Row, issue.Column ?? string.Empty, issue.Message];
            if (rows.TryGetValue(issue.Row, out var row))
            {
                values.AddRange(row.Original);
            }

            writer.Add(values);
        }

        return builder.ToArray();
    }
}
