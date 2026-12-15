using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>Why an import run did not produce a report.</summary>
public enum ImportRunStatus
{
    Done = 0,

    /// <summary>The file cannot be used (not Excel, a required column missing, no data rows, too big).</summary>
    FileError = 1,

    /// <summary>A write named a hash the uploaded file does not have (409).</summary>
    HashMismatch = 2,

    /// <summary>Another write import runs for the company (409).</summary>
    Busy = 3,

    /// <summary>A write without the dry run's hash (400).</summary>
    HashMissing = 4,
}

/// <summary>What one run of the engine gives back: a report, or why there is none; every issue for the error report file.</summary>
public sealed record ImportRun(ImportRunStatus Status, string? Error, ImportReport? Report, IReadOnlyList<ImportIssue> AllIssues, ExcelSheet? Sheet)
{
    public const string HashMismatchMessage = "Dosya denemeden sonra değişmiş; önce yeniden deneyin.";
    public const string BusyMessage = "Başka bir içe aktarım sürüyor; bitince yeniden deneyin.";
    public const string HashMissingMessage = "Yazmadan önce dosyayı deneyin.";
}

/// <summary>
/// What a run is asked to do. <paramref name="WriteCancellation"/> is the only token the write phase listens to once the
/// first part is written (the host passes its shutdown token): a closed tab or a client timeout must not stop a write
/// half-way and skip its follow-up (index rebuild, version raise).
/// </summary>
public sealed record ImportRequest(
    ImportMode Mode,
    bool Commit,
    string? ExpectedHash,
    Guid CompanyId,
    Guid? UserId,
    IImportPermissions Permissions,
    IReadOnlyDictionary<string, string>? Parameters = null,
    CancellationToken WriteCancellation = default);

/// <summary>One write import per company at a time (a dry run takes no lock). A singleton.</summary>
public sealed class ImportLocks
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> locks = new();

    public SemaphoreSlim For(Guid companyId) => locks.GetOrAdd(companyId, _ => new SemaphoreSlim(1, 1));
}

/// <summary>
/// Runs an import in two phases (ADR 0011). Reads the file and hashes it (SHA-256); validates every row, part by part,
/// with the template, marking a natural key written twice; a dry run stops there and writes nothing. A write needs the
/// dry run's hash, takes the company's import lock, validates again, writes nothing if any row is invalid, and then
/// writes part by part. Parts are separate transactions: when a part turns out invalid while writing (a race), the
/// parts before it stay written, the run stops and the report says how to finish (upload the same file again).
/// Once writing starts it runs to the end on <see cref="ImportRequest.WriteCancellation"/>, not on the request's token,
/// and the template's follow-up (<see cref="IImportTemplate.WrittenAsync"/>) always runs for what was written.
/// </summary>
public sealed class ImportEngine(ImportLocks locks, ILogger<ImportEngine> logger)
{
    public const string HasErrorsMessage = "{0} satırda hata var; hiçbir satır yazılmadı. Dosyayı düzeltip yeniden deneyin.";

    public const string WrittenFailedNote =
        "Satırlar yazıldı, ancak arama dizini ve eşdeğerlik yenilemesi tamamlanamadı; birkaç dakika içinde kendiliğinden yenilenir.";

    public async Task<ImportRun> RunAsync(IImportTemplate template, Stream file, ImportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(request);

        var parameters = request.Parameters ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var columns = await template.ColumnsAsync(parameters, cancellationToken);
        var hash = Hash(file);
        var sheet = ExcelSheetReader.Read(file, columns);
        if (sheet.Error is not null)
        {
            return new ImportRun(ImportRunStatus.FileError, sheet.Error, null, [], null);
        }

        if (request.Commit && string.IsNullOrWhiteSpace(request.ExpectedHash))
        {
            return new ImportRun(ImportRunStatus.HashMissing, ImportRun.HashMissingMessage, null, [], sheet);
        }

        if (request.Commit && !string.Equals(request.ExpectedHash!.Trim(), hash, StringComparison.OrdinalIgnoreCase))
        {
            return new ImportRun(ImportRunStatus.HashMismatch, ImportRun.HashMismatchMessage, null, [], sheet);
        }

        var mode = template.SupportsUpdate ? request.Mode : ImportMode.AddOnly;
        var context = new ImportContext(
            ImportIdFor(hash, template.Key, request.CompanyId), mode, request.Commit, request.CompanyId, request.UserId,
            request.Permissions, sheet, parameters);

        if (!request.Commit)
        {
            try
            {
                return await DryRunAsync(template, sheet, context, hash, cancellationToken);
            }
            catch (ImportFileException refusal)
            {
                return new ImportRun(ImportRunStatus.FileError, refusal.Message, null, [], sheet);
            }
        }

        var gate = locks.For(request.CompanyId);
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            return new ImportRun(ImportRunStatus.Busy, ImportRun.BusyMessage, null, [], sheet);
        }

        try
        {
            return await WriteAsync(template, sheet, context, hash, cancellationToken, request.WriteCancellation);
        }
        catch (ImportFileException refusal)
        {
            // Raised while validating, before any part is written (ApplyAsync's exceptions stop the write instead).
            return new ImportRun(ImportRunStatus.FileError, refusal.Message, null, [], sheet);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The SHA-256 of the stream's bytes, lower-case hex; the stream is left at its start.</summary>
    public static string Hash(Stream file)
    {
        file.Position = 0;
        var hash = Convert.ToHexStringLower(SHA256.HashData(file));
        file.Position = 0;
        return hash;
    }

    /// <summary>The deterministic id of an import: the same file, template and company always give the same Guid.</summary>
    public static Guid ImportIdFor(string fileHash, string templateKey, Guid companyId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{fileHash.ToLowerInvariant()}|{templateKey}|{companyId:N}"));
        var id = bytes.AsSpan(0, 16).ToArray();
        id[7] = (byte)((id[7] & 0x0F) | 0x80); // version 8 (name-based, custom hash)
        id[8] = (byte)((id[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(id);
    }

    private async Task<ImportRun> DryRunAsync(IImportTemplate template, ExcelSheet sheet, ImportContext context, string hash, CancellationToken cancellationToken)
    {
        var plan = await ValidateAsync(template, sheet, context, cancellationToken);
        var issues = Issues(plan, sheet);
        logger.LogInformation(
            "Excel import dry run {Template} {ImportId} by {UserId}: {Rows} rows, {Invalid} invalid",
            template.Key, context.ImportId, context.UserId, sheet.Rows.Count, plan.Count(p => p.Outcome.IsInvalid));
        return new ImportRun(ImportRunStatus.Done, null, Report(template, context, hash, committed: false, plan, issues, null, 0), issues, sheet);
    }

    private async Task<ImportRun> WriteAsync(
        IImportTemplate template, ExcelSheet sheet, ImportContext context, string hash, CancellationToken cancellationToken, CancellationToken writeCancellation)
    {
        // Until the first part is written the request may still be abandoned: nothing is written then.
        var plan = await ValidateAsync(template, sheet, context, cancellationToken);
        var issues = Issues(plan, sheet);
        var invalid = plan.Count(p => p.Outcome.IsInvalid);
        if (invalid > 0)
        {
            var refused = string.Format(System.Globalization.CultureInfo.InvariantCulture, HasErrorsMessage, invalid);
            return new ImportRun(ImportRunStatus.Done, null, Report(template, context, hash, committed: false, plan, issues, refused, 0), issues, sheet);
        }

        var outcomeByRow = plan.ToDictionary(p => p.Row.Number, p => p.Outcome);
        var written = new Dictionary<int, ImportOutcome>();
        string? stopped = null;
        var raceIssues = new List<ImportIssue>();

        // A part answered with the wrong number of outcomes may have been written: the follow-up runs for it too.
        var unaccounted = false;
        try
        {
            foreach (var part in template.Partition(sheet.Rows))
            {
                var toWrite = part.Where(row => outcomeByRow[row.Number].Writes).ToList();
                if (toWrite.Count == 0)
                {
                    continue;
                }

                IReadOnlyList<ImportOutcome> results;
                try
                {
                    results = await template.ApplyAsync(toWrite, context, writeCancellation);
                }
                catch (OperationCanceledException) when (writeCancellation.IsCancellationRequested)
                {
                    logger.LogWarning("Excel import {Template} {ImportId} stopped by the host while writing", template.Key, context.ImportId);
                    stopped = Stop(Count(written), "sunucu kapanırken yazma kesildi");
                    break;
                }
                catch (Exception exception)
                {
                    logger.LogError(
                        "Excel import {Template} {ImportId} failed while writing a part: {Error}",
                        template.Key, context.ImportId, ErrorKind(exception));
                    stopped = Stop(Count(written), "yazma sırasında beklenmeyen bir hata oldu");
                    break;
                }

                if (results.Count != toWrite.Count)
                {
                    logger.LogError(
                        "Excel import {Template} {ImportId}: the template answered {Outcomes} outcomes for {Rows} rows",
                        template.Key, context.ImportId, results.Count, toWrite.Count);
                    unaccounted = true;
                    stopped = Stop(Count(written), "yazma sırasında beklenmeyen bir hata oldu");
                    break;
                }

                var failed = toWrite.Zip(results).Where(pair => pair.Second.IsInvalid).ToList();
                if (failed.Count > 0)
                {
                    raceIssues.AddRange(failed.SelectMany(pair => pair.Second.Issues.Select(issue => new ImportIssue(pair.First.Number, NullIfEmpty(sheet.ColumnAsWritten(issue.Column)), issue.Message))));
                    stopped = Stop(Count(written), $"{failed.Count} satır denemeden sonra değişen kayıtlar yüzünden yazılamadı");
                    break;
                }

                foreach (var (row, outcome) in toWrite.Zip(results))
                {
                    written[row.Number] = outcome;
                }
            }
        }
        finally
        {
            // Always, for what was written (or touched before a part failed): the index rebuild, the version raise, the notes.
            if (Count(written) > 0 || unaccounted || context.Touched)
            {
                try
                {
                    await template.WrittenAsync(context, Count(written), CancellationToken.None);
                }
                catch (Exception exception)
                {
                    logger.LogError(
                        "Excel import {Template} {ImportId}: the follow-up after writing failed: {Error}",
                        template.Key, context.ImportId, ErrorKind(exception));
                    context.AddNote(WrittenFailedNote);
                }
            }
        }

        var writtenCount = Count(written);

        // The report counts what was written; a row planned for writing but not reached after a stop is in no count.
        var final = plan
            .Select(p => written.TryGetValue(p.Row.Number, out var done) ? p with { Outcome = done } : p.Outcome.Writes ? null : p)
            .OfType<PlannedRow>()
            .ToList();
        logger.LogInformation(
            "Excel import {Template} {ImportId} by {UserId}: {Rows} rows, {Written} written{Stopped}",
            template.Key, context.ImportId, context.UserId, sheet.Rows.Count, writtenCount, stopped is null ? string.Empty : " (stopped)");
        return new ImportRun(ImportRunStatus.Done, null, Report(template, context, hash, committed: true, final, raceIssues, stopped, writtenCount), raceIssues, sheet);
    }

    private static int Count(Dictionary<int, ImportOutcome> written) => written.Values.Count(o => o.Writes);

    private static string Stop(int written, string why) => written == 0
        ? $"Hiçbir satır yazılmadı: {why}. Dosyayı yeniden deneyip yazın."
        : $"{written} satır yazıldı, sonra {why}; işlem durdu. Kalanı aynı dosyayı yeniden deneyip yazarak tamamlayın "
          + "(\"Yalnız yeni kayıt ekle\" kipinde yazılmış satırlar \"Aynı\" sayılır).";

    /// <summary>
    /// What went wrong, for the log, without cell data (ADR 0011): the exception type and, for a database error, the SQL
    /// error number. The message is left out: a unique-index error carries the duplicate key's value, which is a cell.
    /// </summary>
    internal static string ErrorKind(Exception exception)
    {
        var sql = exception as SqlException ?? (exception as DbUpdateException)?.InnerException as SqlException;
        return sql is null ? exception.GetType().Name : $"{exception.GetType().Name} (SQL {sql.Number})";
    }

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    private sealed record PlannedRow(ExcelRow Row, ImportOutcome Outcome);

    /// <summary>Validates the whole file: reader issues first, then the file-wide key check, then the template part by part.</summary>
    private static async Task<List<PlannedRow>> ValidateAsync(IImportTemplate template, ExcelSheet sheet, ImportContext context, CancellationToken cancellationToken)
    {
        var decided = new Dictionary<int, ImportOutcome>();
        foreach (var row in sheet.Rows)
        {
            if (row.Issues.Count > 0)
            {
                decided[row.Number] = ImportOutcome.Invalid(row.Issues);
                continue;
            }

            if (template.KeyOf(row) is { } key && !context.TryClaim(key, row.Number, out var first))
            {
                decided[row.Number] = ImportOutcome.Invalid(string.Empty, ImportContext.SameAs(first));
            }
        }

        foreach (var part in template.Partition(sheet.Rows))
        {
            var open = part.Where(row => !decided.ContainsKey(row.Number)).ToList();
            if (open.Count == 0)
            {
                continue;
            }

            var outcomes = await template.ValidateAsync(open, context, cancellationToken);
            if (outcomes.Count != open.Count)
            {
                throw new InvalidOperationException($"Template {template.Key} answered {outcomes.Count} outcomes for {open.Count} rows.");
            }

            foreach (var (row, outcome) in open.Zip(outcomes))
            {
                decided[row.Number] = outcome;
            }
        }

        await template.ValidatedAsync(context, cancellationToken);
        return [.. sheet.Rows.Select(row => new PlannedRow(row, decided[row.Number]))];
    }

    private static List<ImportIssue> Issues(IEnumerable<PlannedRow> plan, ExcelSheet sheet) =>
        [.. plan.Where(p => p.Outcome.IsInvalid)
            .SelectMany(p => p.Outcome.Issues.Select(issue => new ImportIssue(p.Row.Number, NullIfEmpty(sheet.ColumnAsWritten(issue.Column)), issue.Message)))];

    private static ImportReport Report(
        IImportTemplate template, ImportContext context, string hash, bool committed, IReadOnlyList<PlannedRow> plan,
        IReadOnlyList<ImportIssue> issues, string? stopped, int written)
    {
        var warnings = context.Sheet.Warnings.Concat(context.Warnings).Distinct(StringComparer.Ordinal).ToList();
        return new ImportReport(
            template.Key,
            context.Mode,
            committed,
            hash,
            context.ImportId,
            context.Sheet.Rows.Count,
            plan.Count(p => p.Outcome.Kind == ImportOutcomeKind.Create),
            plan.Count(p => p.Outcome.Kind == ImportOutcomeKind.Update),
            plan.Count(p => p.Outcome.Kind == ImportOutcomeKind.Unchanged),
            plan.Count(p => p.Outcome.Kind == ImportOutcomeKind.Invalid),
            [.. issues.Take(ImportReport.MaxIssues)],
            issues.Count,
            warnings,
            [.. context.Notes],
            stopped,
            written);
    }
}
