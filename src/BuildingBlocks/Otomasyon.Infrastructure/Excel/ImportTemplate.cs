using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>What a template decided about one row.</summary>
public enum ImportOutcomeKind
{
    Create = 1,
    Update = 2,
    Unchanged = 3,
    Invalid = 4,
}

/// <summary>A template's answer for one row: create, update, leave alone ("Zaten var"), or refuse with reasons.</summary>
public sealed record ImportOutcome(ImportOutcomeKind Kind, IReadOnlyList<ExcelCellIssue> Issues)
{
    public static readonly ImportOutcome Create = new(ImportOutcomeKind.Create, []);
    public static readonly ImportOutcome Update = new(ImportOutcomeKind.Update, []);
    public static readonly ImportOutcome Unchanged = new(ImportOutcomeKind.Unchanged, []);

    public bool IsInvalid => Kind == ImportOutcomeKind.Invalid;

    public bool Writes => Kind is ImportOutcomeKind.Create or ImportOutcomeKind.Update;

    public static ImportOutcome Invalid(string column, string message) => new(ImportOutcomeKind.Invalid, [new ExcelCellIssue(column, message)]);

    public static ImportOutcome Invalid(IReadOnlyList<ExcelCellIssue> issues) => new(ImportOutcomeKind.Invalid, issues);
}

/// <summary>Answers permission questions for the user running an import (the host checks them on the request's channel).</summary>
public interface IImportPermissions
{
    Task<bool> HasAsync(string permissionKey, CancellationToken cancellationToken = default);
}

/// <summary>
/// One import run as a template sees it (ADR 0011). <see cref="ImportId"/> is deterministic: the same file, template and
/// company always give the same id (issue 14 derives its idempotency keys from it). Templates add report notes and
/// warnings here and claim natural keys to catch a key written twice in the file.
/// </summary>
public sealed class ImportContext
{
    private readonly Dictionary<string, int> claimed = new(StringComparer.Ordinal);
    private readonly List<string> notes = [];
    private readonly List<string> warnings = [];

    public ImportContext(
        Guid importId,
        ImportMode mode,
        bool commit,
        Guid companyId,
        Guid? userId,
        IImportPermissions permissions,
        ExcelSheet sheet,
        IReadOnlyDictionary<string, string>? parameters = null)
    {
        ImportId = importId;
        Mode = mode;
        Commit = commit;
        CompanyId = companyId;
        UserId = userId;
        Permissions = permissions;
        Sheet = sheet;
        Parameters = parameters ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public Guid ImportId { get; }

    public ImportMode Mode { get; }

    /// <summary>False for a dry run: nothing may be written (no table, counter, brand, event, version or index).</summary>
    public bool Commit { get; }

    public Guid CompanyId { get; }

    public Guid? UserId { get; }

    public IImportPermissions Permissions { get; }

    /// <summary>The file as read; <see cref="ExcelSheet.HasColumn"/> tells a missing column from a blank cell.</summary>
    public ExcelSheet Sheet { get; }

    /// <summary>Query parameters the template asked for (<see cref="IImportTemplate.Parameter"/>).</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; }

    public IReadOnlyList<string> Notes => notes;

    public IReadOnlyList<string> Warnings => warnings;

    public bool Updates => Mode == ImportMode.AddAndUpdate;

    /// <summary>
    /// Whether a write call changed something outside its part's own transaction before it answered, so the follow-up
    /// (<see cref="IImportTemplate.WrittenAsync"/>) must run even if no row was written (issue 14 fix round, M-6: an
    /// opening part opens its cards before its posting, and the cards stay when the posting is refused).
    /// </summary>
    public bool Touched { get; private set; }

    /// <summary>Says the follow-up must run even if no row ends up written (<see cref="Touched"/>).</summary>
    public void MarkTouched() => Touched = true;

    public void AddNote(string note)
    {
        if (!notes.Contains(note, StringComparer.Ordinal))
        {
            notes.Add(note);
        }
    }

    public void AddWarning(string warning)
    {
        if (!warnings.Contains(warning, StringComparer.Ordinal))
        {
            warnings.Add(warning);
        }
    }

    /// <summary>
    /// Claims a natural key for row <paramref name="row"/>. False when an earlier row of the file holds it; that row's
    /// number comes back in <paramref name="firstRow"/>. Claiming the same key again from the same row is allowed.
    /// </summary>
    public bool TryClaim(string key, int row, out int firstRow)
    {
        if (claimed.TryGetValue(key, out firstRow))
        {
            return firstRow == row;
        }

        claimed[key] = row;
        firstRow = row;
        return true;
    }

    /// <summary>The Turkish reason for a key written twice.</summary>
    public static string SameAs(int firstRow) => $"{firstRow}. satırla aynı kayıt; her kayıt dosyada bir kez olmalı.";
}

/// <summary>
/// An Excel import template (GLOSSARY: İçe Aktarım Şablonu). A module implements it and registers it in DI; the host
/// lists and runs every registered template through <see cref="ImportEngine"/>. Rows reach the template in parts
/// (<see cref="Partition"/>): every part is validated before any part is written, and nothing is written when any
/// row is invalid. <see cref="ApplyAsync"/> writes one part in one transaction: it either writes the whole part or,
/// when a row turned invalid since validation (someone wrote the same record meanwhile), writes nothing of it and
/// says which rows; the engine then stops.
/// </summary>
public interface IImportTemplate
{
    /// <summary>The route key, lower case Turkish without diacritics (e.g. <c>raflar</c>).</summary>
    string Key { get; }

    /// <summary>The Turkish title the screen and the file name use.</summary>
    string Title { get; }

    IReadOnlyList<ExcelColumn> Columns { get; }

    /// <summary>The permission that lets a user write with this template (on its own; ADR 0011).</summary>
    string ImportPermission { get; }

    /// <summary>The export permission of the matching list, if the list can be exported.</summary>
    string? ExportPermission => null;

    /// <summary>The key of the matching export source, if any.</summary>
    string? ExportKey => null;

    /// <summary>False when known rows are never updated (shelves): the mode is ignored.</summary>
    bool SupportsUpdate => true;

    /// <summary>How many rows a part holds at most.</summary>
    int BatchSize => 500;

    /// <summary>A query parameter the template needs (the base code template: <c>categoryId</c>).</summary>
    string? Parameter => null;

    /// <summary>Extra lines for the guide sheet.</summary>
    IReadOnlyList<string> GuideNotes => [];

    /// <summary>The columns for a parameter (the base code template adds the category's attributes).</summary>
    Task<IReadOnlyList<ExcelColumn>> ColumnsAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken) =>
        Task.FromResult(Columns);

    /// <summary>
    /// The row's natural key for the file-wide duplicate check, or null when the row has none or the template checks
    /// keys itself (with <see cref="ImportContext.TryClaim"/>).
    /// </summary>
    string? KeyOf(ExcelRow row) => null;

    /// <summary>Splits the file into parts; by default runs of <see cref="BatchSize"/> rows in file order.</summary>
    IEnumerable<IReadOnlyList<ExcelRow>> Partition(IReadOnlyList<ExcelRow> rows) => rows.Chunk(Math.Max(1, BatchSize));

    /// <summary>Decides every row of the part without writing anything; one outcome per row, in order.</summary>
    Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken);

    /// <summary>Called once after the whole file is validated (dry run and write alike): a place for notes.</summary>
    Task ValidatedAsync(ImportContext context, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Writes the part's create and update rows (<paramref name="part"/> holds only those) in one transaction and answers
    /// one outcome per row. Any invalid outcome means nothing of the part was written.
    /// </summary>
    Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken);

    /// <summary>
    /// Called once after writing when at least one row was written, or a write call marked the run
    /// <see cref="ImportContext.Touched"/>: bump versions, refresh indexes, add notes.
    /// </summary>
    Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Helpers templates share.</summary>
public static class ImportRows
{
    /// <summary>The folded form a name is matched by (marka, kategori, birim).</summary>
    public static string NameKey(string text) => SearchText.Fold(text);
}

/// <summary>A template's query parameter is missing or wrong; the host answers 400 with <see cref="Exception.Message"/>.</summary>
public sealed class ImportParameterException(string message) : Exception(message);

/// <summary>
/// The template refuses the whole file while validating it (issue 14 fix round, I-1: written parts that do not match the
/// file's parts). The engine answers a file error with <see cref="Exception.Message"/>; nothing is written.
/// </summary>
public sealed class ImportFileException(string message) : Exception(message);
