using Microsoft.Extensions.Logging.Abstractions;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

public sealed class ImportEngineTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_dry_run_never_writes()
    {
        var template = new FakeTemplate();
        using var file = Rows("A", "B", "C");

        var run = await Engine().RunAsync(template, file, Request(commit: false), Ct);

        Assert.Equal(ImportRunStatus.Done, run.Status);
        Assert.False(run.Report!.Committed);
        Assert.Equal(3, run.Report.Created);
        Assert.Equal(0, template.ApplyCalls);
        Assert.Equal(64, run.Report.FileHash.Length);
    }

    [Fact]
    public async Task Nothing_is_written_when_any_row_is_invalid()
    {
        var template = new FakeTemplate();
        using var file = Rows("A", "BAD", "C");
        var hash = ImportEngine.Hash(file);

        var run = await Engine().RunAsync(template, file, Request(commit: true, hash), Ct);

        Assert.False(run.Report!.Committed);
        Assert.Equal(0, template.ApplyCalls);
        Assert.Equal(1, run.Report.Invalid);
        Assert.StartsWith("1 satırda hata var", run.Report.Stopped, StringComparison.Ordinal);
        var issue = Assert.Single(run.Report.Issues);
        Assert.Equal(3, issue.Row);
        Assert.Equal("Kod", issue.Column);
    }

    [Fact]
    public async Task A_key_written_twice_makes_the_later_rows_invalid()
    {
        using var file = Rows("A", "B", "a", "A");

        var run = await Engine().RunAsync(new FakeTemplate(), file, Request(commit: false), Ct);

        Assert.Equal(2, run.Report!.Invalid);
        Assert.Equal([4, 5], run.Report.Issues.Select(issue => issue.Row));
        Assert.All(run.Report.Issues, issue => Assert.Equal("2. satırla aynı kayıt; her kayıt dosyada bir kez olmalı.", issue.Message));
    }

    [Fact]
    public async Task A_write_needs_the_hash_of_the_same_file()
    {
        var template = new FakeTemplate();
        using var file = Rows("A");

        var missing = await Engine().RunAsync(template, file, Request(commit: true, null), Ct);
        var mismatch = await Engine().RunAsync(template, file, Request(commit: true, new string('0', 64)), Ct);

        Assert.Equal(ImportRunStatus.HashMissing, missing.Status);
        Assert.Equal(ImportRunStatus.HashMismatch, mismatch.Status);
        Assert.Equal("Dosya denemeden sonra değişmiş; önce yeniden deneyin.", mismatch.Error);
        Assert.Equal(0, template.ApplyCalls);
    }

    [Fact]
    public async Task Rows_are_written_in_parts_of_the_batch_size()
    {
        var template = new FakeTemplate { Batch = 500 };
        using var file = Rows([.. Enumerable.Range(0, 1000).Select(i => $"K{i}")]);
        var hash = ImportEngine.Hash(file);

        var run = await Engine().RunAsync(template, file, Request(commit: true, hash), Ct);

        Assert.True(run.Report!.Committed);
        Assert.Equal(2, template.ApplyCalls);
        Assert.Equal(1000, template.Written.Count);
        Assert.Equal(1000, run.Report.Created);
        Assert.Equal(1000, run.Report.Written);
        Assert.Equal(1, template.WrittenCalls);
    }

    [Fact]
    public async Task The_import_id_depends_on_file_template_and_company_only()
    {
        var hash = new string('a', 64);
        var id = ImportEngine.ImportIdFor(hash, "raflar", Company);

        Assert.Equal(id, ImportEngine.ImportIdFor(hash.ToUpperInvariant(), "raflar", Company));
        Assert.NotEqual(id, ImportEngine.ImportIdFor(new string('b', 64), "raflar", Company));
        Assert.NotEqual(id, ImportEngine.ImportIdFor(hash, "cariler", Company));
        Assert.NotEqual(id, ImportEngine.ImportIdFor(hash, "raflar", Guid.NewGuid()));

        using var file = Rows("A");
        var first = await Engine().RunAsync(new FakeTemplate(), file, Request(commit: false), Ct);
        var second = await Engine().RunAsync(new FakeTemplate(), file, Request(commit: false), Ct);
        Assert.Equal(first.Report!.ImportId, second.Report!.ImportId);
    }

    [Fact]
    public async Task A_header_only_file_has_no_data_rows()
    {
        using var file = Rows();

        var run = await Engine().RunAsync(new FakeTemplate(), file, Request(commit: false), Ct);

        Assert.Equal(ImportRunStatus.FileError, run.Status);
        Assert.Equal("Dosyada veri satırı yok.", run.Error);
    }

    [Fact]
    public async Task A_race_in_the_second_part_keeps_the_first_part_and_stops()
    {
        var template = new FakeTemplate { Batch = 2, RaceOn = "C" };
        using var file = Rows("A", "B", "C", "D", "E");
        var hash = ImportEngine.Hash(file);

        var run = await Engine().RunAsync(template, file, Request(commit: true, hash), Ct);

        Assert.True(run.Report!.Committed);
        Assert.Equal(["A", "B"], template.Written);
        Assert.Equal(2, run.Report.Written);
        Assert.Equal(2, run.Report.Created);
        Assert.Equal(2, template.ApplyCalls);
        Assert.StartsWith("2 satır yazıldı", run.Report.Stopped, StringComparison.Ordinal);
        Assert.Equal(4, Assert.Single(run.Report.Issues).Row);
    }

    [Fact]
    public async Task Known_rows_are_left_alone_and_not_written()
    {
        var template = new FakeTemplate { Known = { "B" } };
        using var file = Rows("A", "B");
        var hash = ImportEngine.Hash(file);

        var run = await Engine().RunAsync(template, file, Request(commit: true, hash), Ct);

        Assert.Equal(["A"], template.Written);
        Assert.Equal(1, run.Report!.Created);
        Assert.Equal(1, run.Report.Unchanged);
    }

    [Fact]
    public async Task A_second_write_for_the_same_company_waits_for_none()
    {
        var locks = new ImportLocks();
        var gate = locks.For(Company);
        await gate.WaitAsync(Ct);
        try
        {
            using var file = Rows("A");
            var run = await new ImportEngine(locks, NullLogger<ImportEngine>.Instance)
                .RunAsync(new FakeTemplate(), file, Request(commit: true, ImportEngine.Hash(file)), Ct);
            Assert.Equal(ImportRunStatus.Busy, run.Status);

            // A dry run takes no lock.
            var dry = await new ImportEngine(locks, NullLogger<ImportEngine>.Instance)
                .RunAsync(new FakeTemplate(), file, Request(commit: false), Ct);
            Assert.Equal(ImportRunStatus.Done, dry.Status);
        }
        finally
        {
            gate.Release();
        }
    }

    [Fact]
    public async Task The_error_report_lists_every_issue_with_the_row()
    {
        using var file = Rows("A", "BAD", "BAD2");
        var run = await Engine().RunAsync(new FakeTemplate(), file, Request(commit: false), Ct);

        var bytes = ImportReportWorkbook.Build("Deneme", run.Sheet!, run.AllIssues);

        ExcelColumn[] columns = [new("Satır"), new("Sütun"), new("Neden"), new("Kod")];
        var report = ExcelSheetReader.Read(new MemoryStream(bytes), columns);
        Assert.Equal(2, report.Rows.Count);
        Assert.Equal("3", report.Rows[0]["Satır"]);
        Assert.Equal("BAD", report.Rows[0]["Kod"]);
        Assert.Equal("4", report.Rows[1]["Satır"]);
    }

    private static ImportEngine Engine() => new(new ImportLocks(), NullLogger<ImportEngine>.Instance);

    private static ImportRequest Request(bool commit, string? hash = null) =>
        new(ImportMode.AddOnly, commit, hash, Company, null, new AllowAll());

    private static MemoryStream Rows(params string[] codes) =>
        ExcelTestFiles.Text([["Kod"], .. codes.Select(code => new[] { code })]);

    private sealed class AllowAll : IImportPermissions
    {
        public Task<bool> HasAsync(string permissionKey, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    /// <summary>Codes starting with BAD are invalid; <see cref="Known"/> codes exist; <see cref="RaceOn"/> turns invalid while writing.</summary>
    private sealed class FakeTemplate : IImportTemplate
    {
        public int Batch { get; init; } = 500;

        public string? RaceOn { get; init; }

        public HashSet<string> Known { get; } = [];

        public List<string> Written { get; } = [];

        public int ApplyCalls { get; private set; }

        public int WrittenCalls { get; private set; }

        public string Key => "deneme";

        public string Title => "Deneme";

        public IReadOnlyList<ExcelColumn> Columns { get; } = [new("Kod", ExcelColumnKind.Code, Required: true, IsKey: true)];

        public string ImportPermission => "Test.Things.Import";

        public int BatchSize => Batch;

        public string? KeyOf(ExcelRow row) => ExcelValue.Upper(row["Kod"]);

        public Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ImportOutcome>>([.. part.Select(row =>
                row["Kod"].StartsWith("BAD", StringComparison.Ordinal) ? ImportOutcome.Invalid("Kod", "Kötü kod.")
                : Known.Contains(row["Kod"]) ? ImportOutcome.Unchanged
                : ImportOutcome.Create)]);

        public Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
        {
            ApplyCalls++;
            if (part.Any(row => row["Kod"] == RaceOn))
            {
                return Task.FromResult<IReadOnlyList<ImportOutcome>>([.. part.Select(row =>
                    row["Kod"] == RaceOn ? ImportOutcome.Invalid("Kod", "Bu arada açıldı.") : ImportOutcome.Create)]);
            }

            Written.AddRange(part.Select(row => row["Kod"]));
            return Task.FromResult<IReadOnlyList<ImportOutcome>>([.. part.Select(_ => ImportOutcome.Create)]);
        }

        public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken)
        {
            WrittenCalls++;
            return Task.CompletedTask;
        }
    }
}
