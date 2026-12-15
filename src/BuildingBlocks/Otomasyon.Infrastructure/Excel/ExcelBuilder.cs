using ClosedXML.Excel;
using Otomasyon.SharedKernel;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>
/// Writes <c>.xlsx</c> files: a template, an export, an error report (issue 13). Each data sheet gets a bold, frozen,
/// filtered header row; code columns are formatted as text so <c>0012</c> and <c>6004 ZZ</c> stay as written; dates are
/// <c>dd.MM.yyyy</c>. Text is always written as a text cell, never as a formula, so a value like <c>=1+1</c> or
/// <c>@SUM(A1)</c> opens as the text it is (formula injection guard) and keeps no added <c>'</c>.
/// </summary>
public sealed class ExcelBuilder : IDisposable
{
    private readonly XLWorkbook workbook = new();

    /// <summary>Adds a data sheet with its header row; rows go in through the returned writer.</summary>
    public ExcelSheetWriter AddSheet(string name, IReadOnlyList<ExcelColumn> columns)
    {
        var sheet = workbook.AddWorksheet(SheetName(name));
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var cell = sheet.Cell(1, i + 1);
            cell.Value = column.Header;
            var excelColumn = sheet.Column(i + 1);
            excelColumn.Width = column.Width > 0 ? column.Width : Math.Clamp(column.Header.Length + 4, 12, 40);
            switch (column.Kind)
            {
                case ExcelColumnKind.Code:
                case ExcelColumnKind.Text:
                    excelColumn.Style.NumberFormat.Format = "@";
                    break;
                case ExcelColumnKind.Date:
                    excelColumn.Style.NumberFormat.Format = "dd.MM.yyyy";
                    break;
                case ExcelColumnKind.Integer:
                    excelColumn.Style.NumberFormat.Format = "0";
                    break;
                case ExcelColumnKind.Number:
                case ExcelColumnKind.Boolean:
                    break;
            }
        }

        if (columns.Count > 0)
        {
            var header = sheet.Range(1, 1, 1, columns.Count);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
            header.SetAutoFilter();
            sheet.SheetView.FreezeRows(1);
        }

        return new ExcelSheetWriter(sheet, columns);
    }

    /// <summary>
    /// Adds the "Açıklama" sheet: one row per column (header, required, what to write, example, key column). With
    /// <paramref name="exampleRow"/> an example data row follows below, on this sheet only, so it is never imported.
    /// </summary>
    public void AddGuide(IReadOnlyList<ExcelColumn> columns, string? title = null, bool exampleRow = true, IReadOnlyList<string>? notes = null)
    {
        var sheet = workbook.AddWorksheet(ExcelLimits.GuideSheet);
        var row = 1;
        if (!string.IsNullOrWhiteSpace(title))
        {
            sheet.Cell(row, 1).Value = title;
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row, 1).Style.Font.FontSize = 13;
            row += 2;
        }

        string[] headers = ["Sütun", "Zorunlu", "Ne yazılır", "Örnek", "Anahtar sütun"];
        for (var i = 0; i < headers.Length; i++)
        {
            sheet.Cell(row, i + 1).Value = headers[i];
        }

        sheet.Range(row, 1, row, headers.Length).Style.Font.Bold = true;
        foreach (var column in columns)
        {
            row++;
            sheet.Cell(row, 1).Value = column.Header;
            sheet.Cell(row, 2).Value = column.Required ? "Evet" : "Hayır";
            sheet.Cell(row, 3).Value = DescriptionWithAliases(column);
            sheet.Cell(row, 4).Value = column.Example;
            sheet.Cell(row, 5).Value = column.IsKey ? "Evet" : string.Empty;
        }

        foreach (var note in notes ?? [])
        {
            row += 2;
            sheet.Cell(row, 1).Value = note;
        }

        if (exampleRow && columns.Count > 0)
        {
            row += 2;
            sheet.Cell(row, 1).Value = "Örnek satır (bu sayfadaki satır içe aktarılmaz; ilk sayfaya kendi satırlarınızı yazın):";
            sheet.Cell(row, 1).Style.Font.Italic = true;
            row++;
            for (var i = 0; i < columns.Count; i++)
            {
                sheet.Cell(row, i + 1).Value = columns[i].Header;
                sheet.Cell(row + 1, i + 1).Value = columns[i].Example;
            }

            sheet.Range(row, 1, row, columns.Count).Style.Font.Bold = true;
        }

        sheet.Column(1).Width = 26;
        sheet.Column(2).Width = 10;
        sheet.Column(3).Width = 80;
        sheet.Column(3).Style.Alignment.WrapText = true;
        sheet.Column(4).Width = 22;
        sheet.Column(5).Width = 14;
    }

    /// <summary>A column's guide text, with the other headers it is read under (review 14, platform M2).</summary>
    public static string DescriptionWithAliases(ExcelColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return column.Aliases.Count == 0
            ? column.Description
            : $"{column.Description} Dosyada {string.Join(" ya da ", column.Aliases)} başlığıyla da okunur.".TrimStart();
    }

    /// <summary>The finished file.</summary>
    public byte[] ToArray()
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public void Dispose() => workbook.Dispose();

    /// <summary>Excel sheet names: at most 31 characters, none of <c>: \ / ? * [ ]</c>.</summary>
    private static string SheetName(string name)
    {
        var clean = new string([.. name.Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']'))]).Trim();
        if (clean.Length == 0)
        {
            clean = "Sayfa1";
        }

        return clean.Length > 31 ? clean[..31] : clean;
    }
}

/// <summary>Appends data rows to one sheet of an <see cref="ExcelBuilder"/>.</summary>
public sealed class ExcelSheetWriter
{
    private readonly IXLWorksheet sheet;
    private readonly IReadOnlyList<ExcelColumn> columns;
    private int next = 2;

    internal ExcelSheetWriter(IXLWorksheet sheet, IReadOnlyList<ExcelColumn> columns)
    {
        this.sheet = sheet;
        this.columns = columns;
    }

    /// <summary>Data rows written so far.</summary>
    public int Rows => next - 2;

    /// <summary>
    /// Writes one row. Values: text (always a text cell), numbers, <see cref="DateOnly"/>/<see cref="DateTime"/>/<see cref="DateTimeOffset"/>,
    /// <see cref="bool"/> (Evet/Hayır), null (blank). A number in a text or code column is written as text.
    /// </summary>
    public void Add(IReadOnlyList<object?> values)
    {
        var row = next++;
        for (var i = 0; i < values.Count && i < columns.Count; i++)
        {
            var value = values[i];
            if (value is null)
            {
                continue;
            }

            var cell = sheet.Cell(row, i + 1);
            var asText = columns[i].Kind is ExcelColumnKind.Text or ExcelColumnKind.Code;
            switch (value)
            {
                case string text:
                    if (text.Length > 0)
                    {
                        cell.Value = text;
                    }

                    break;
                case bool flag:
                    cell.Value = flag ? "Evet" : "Hayır";
                    break;
                case DateOnly date:
                    cell.Value = date.ToDateTime(TimeOnly.MinValue);
                    break;
                case DateTime dateTime:
                    cell.Value = dateTime;
                    break;
                case DateTimeOffset moment:
                    // Istanbul time, as the screens show it (fix round, platform M4): the stored offset is UTC.
                    cell.Value = IstanbulTime.Of(moment).DateTime;
                    break;
                case decimal number when !asText:
                    cell.Value = (double)number;
                    break;
                case int number when !asText:
                    cell.Value = number;
                    break;
                case long number when !asText:
                    cell.Value = number;
                    break;
                case double number when !asText:
                    cell.Value = number;
                    break;
                case IFormattable formattable:
                    cell.Value = formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                default:
                    cell.Value = value.ToString();
                    break;
            }
        }
    }
}
