namespace Otomasyon.SharedKernel.Excel;

/// <summary>
/// What an import does with a row whose natural key already exists (issue 13, S1 = b). The upload screen offers both;
/// <see cref="AddOnly"/> is the default. Shelves have no update: a known shelf is "Zaten var" in either mode.
/// </summary>
public enum ImportMode
{
    /// <summary>Known rows are reported as "Zaten var" and left alone; new rows are added.</summary>
    AddOnly = 1,

    /// <summary>Known rows are updated with their filled cells only; a blank cell never clears a value.</summary>
    AddAndUpdate = 2,
}

/// <summary>One column of an import template as the screen shows it.</summary>
public sealed record ImportColumnInfo(string Header, bool Required, string Description, string Example, bool IsKey);

/// <summary>
/// An import template the caller may use (GLOSSARY: İçe Aktarım Şablonu). <see cref="CanImport"/> needs the template's
/// <c>*.Import</c> permission; <see cref="CanExport"/> its <c>*.Export</c> permission. <see cref="Parameter"/> names a
/// query parameter the blank template and the upload need (the base code template is per category: <c>categoryId</c>).
/// </summary>
public sealed record ImportTemplateInfo(
    string Key,
    string Title,
    IReadOnlyList<ImportColumnInfo> Columns,
    bool CanImport,
    bool CanExport,
    bool SupportsUpdate,
    string? Parameter = null,
    string? ExportKey = null);

/// <summary>One problem with a row: the Excel row number (the header is row 1 when it is the first row), the column header and the reason.</summary>
public sealed record ImportIssue(int Row, string? Column, string Message);

/// <summary>
/// The answer to a dry run or a write (ADR 0011). <see cref="Issues"/> holds the first 200 problems; <see cref="TotalIssues"/>
/// counts all of them (the error report file lists every one). <see cref="FileHash"/> is the SHA-256 of the uploaded
/// bytes: a write must send the hash its dry run returned. <see cref="Stopped"/> is set when a write did not run or
/// stopped part way; <see cref="Written"/> counts the rows written before that.
/// </summary>
public sealed record ImportReport(
    string Template,
    ImportMode Mode,
    bool Committed,
    string FileHash,
    Guid ImportId,
    int Rows,
    int Created,
    int Updated,
    int Unchanged,
    int Invalid,
    IReadOnlyList<ImportIssue> Issues,
    int TotalIssues,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Notes,
    string? Stopped = null,
    int Written = 0)
{
    /// <summary>How many problems the screen shows at most.</summary>
    public const int MaxIssues = 200;
}

/// <summary>A list the caller may download as Excel.</summary>
public sealed record ExportInfo(string Key, string Title);

/// <summary>A list the caller may export ("Excel'e aktar"): <c>GET /api/excel/exports/{Key}</c> with the list's filters.</summary>
public sealed record ExportSourceInfo(string Key, string Title);
