using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>The API with a fake import template whose writes are only counted (issue 13, step 3).</summary>
public class FakeTemplateApiFactory : OtomasyonApiFactory
{
    internal FakeImportTemplate Template { get; } = new();

    internal FakeExportSource Export { get; } = new();

    internal CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IImportTemplate>(Template);
            services.AddSingleton<IExportSource>(Export);
            services.AddSingleton<ILoggerProvider>(Logs);
            services.AddSingleton(new PermissionDefinition(FakeExportSource.View, "Test", "Deneme", "Görüntüle", "Deneme listesi"));
            services.AddSingleton(new PermissionDefinition(FakeImportTemplate.Import, "Test", "Deneme", "İçe aktar", "Deneme şablonu"));
            services.AddSingleton(new PermissionDefinition(FakeImportTemplate.Export, "Test", "Deneme", "Dışa aktar", "Deneme listesi"));
        });
    }
}

/// <summary>Codes starting with BAD are invalid; each written row is counted; a write can be held open with <see cref="Hold"/>.</summary>
internal sealed class FakeImportTemplate : IImportTemplate
{
    public const string Import = "Test.Fake.Import";
    public const string Export = "Test.Fake.Export";

    private int written;

    public int Written => Volatile.Read(ref written);

    public TaskCompletionSource? Hold { get; set; }

    public TaskCompletionSource Entered { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Key => "deneme";

    public string Title => "Deneme";

    public IReadOnlyList<ExcelColumn> Columns { get; } = [new("Kod", ExcelColumnKind.Code, Required: true, Example: "A01", IsKey: true), new("Not")];

    public string ImportPermission => Import;

    public string? ExportPermission => Export;

    public string? KeyOf(ExcelRow row) => ExcelValue.Upper(row["Kod"]);

    /// <summary>The cells each dry run or write read (Kod, Not), last file only.</summary>
    public List<(string Kod, string Not)> Seen { get; } = [];

    public Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        lock (Seen)
        {
            Seen.AddRange(part.Select(row => (row["Kod"], row["Not"])));
        }

        return Task.FromResult<IReadOnlyList<ImportOutcome>>([.. part.Select(row =>
            row["Kod"].StartsWith("BAD", StringComparison.Ordinal) ? ImportOutcome.Invalid("Kod", "Kötü kod.") : ImportOutcome.Create)]);
    }

    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        Entered.TrySetResult();
        if (Hold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        Interlocked.Add(ref written, part.Count);
        return [.. part.Select(_ => ImportOutcome.Create)];
    }
}

public sealed class ExcelEndpointTests(FakeTemplateApiFactory factory) : IClassFixture<FakeTemplateApiFactory>
{
    private static readonly string[] Headers = ["Kod", "Not"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_the_import_permission_the_template_is_not_listed_and_answers_403()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(admin, "excel-yok");

        var list = await client.GetFromJsonAsync<List<ImportTemplateInfo>>("/api/excel/templates", Ct);
        Assert.DoesNotContain(list!, t => t.Key == "deneme");

        using var file = await client.GetAsync("/api/excel/templates/deneme/file", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, file.StatusCode);
        using var import = await client.PostAsync("/api/excel/imports/deneme?commit=false", ExcelTestData.Upload(ExcelTestData.Xlsx(Headers, ["A1", ""])), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, import.StatusCode);
    }

    [Fact]
    public async Task Import_without_export_lists_the_template_without_the_download()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(admin, "excel-ice", FakeImportTemplate.Import);

        var template = Assert.Single((await client.GetFromJsonAsync<List<ImportTemplateInfo>>("/api/excel/templates", Ct))!, t => t.Key == "deneme");

        Assert.True(template.CanImport);
        Assert.False(template.CanExport);
        Assert.Equal(["Kod", "Not"], template.Columns.Select(c => c.Header));
    }

    [Fact]
    public async Task A_phone_only_grant_does_not_open_the_template_on_a_computer()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var user = await TestUsers.CreateAsync(admin, "excel-telefon", []);
        UserPermissionGrant[] grants =
        [
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(FakeImportTemplate.Import, Channels.Phone, UserPermissionEffect.Grant),
        ];
        using (var put = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(grants), Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        }

        var client = await factory.SignedInAsync("excel-telefon", TestUsers.Password);
        using var computer = await client.GetAsync("/api/excel/templates/deneme/file", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, computer.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/excel/templates/deneme/file");
        request.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
        using var phone = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, phone.StatusCode);
    }

    [Fact]
    public async Task An_unknown_template_is_404()
    {
        var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.GetAsync("/api/excel/templates/yok/file", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_blank_template_has_only_the_header_and_a_guide_sheet()
    {
        var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.GetAsync("/api/excel/templates/deneme/file", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Deneme.xlsx", response.Content.Headers.ContentDisposition?.FileNameStar);
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);

        var data = ExcelTestData.ReadSheet(bytes);
        Assert.Equal(["Kod", "Not"], Assert.Single(data));
        var guide = ExcelTestData.ReadSheet(bytes, ExcelLimits.GuideSheet);
        Assert.Contains(guide, row => row[0] == "Kod" && row[3] == "A01");
    }

    [Fact]
    public async Task A_write_of_a_file_with_errors_writes_nothing()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var before = factory.Template.Written;
        var file = ExcelTestData.Xlsx(Headers, ["OK1", ""], ["BAD1", ""], ["OK2", ""]);

        var dry = await admin.TryAsync("deneme", file);
        using var response = await admin.PostAsync($"/api/excel/imports/deneme?commit=true&expectedHash={dry.FileHash}", ExcelTestData.Upload(file), Ct);
        var report = (await response.Content.ReadFromJsonAsync<ImportReport>(Ct))!;

        Assert.False(report.Committed);
        Assert.Equal(1, report.Invalid);
        Assert.Equal(3, Assert.Single(report.Issues).Row);
        Assert.Equal(before, factory.Template.Written);
    }

    [Fact]
    public async Task A_clean_file_is_written()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var before = factory.Template.Written;

        var report = await admin.ImportAsync("deneme", ExcelTestData.Xlsx(Headers, ["W1", ""], ["W2", "not"]));

        Assert.True(report.Committed);
        Assert.Equal(2, report.Created);
        Assert.Equal(before + 2, factory.Template.Written);
    }

    [Fact]
    public async Task A_write_with_another_files_hash_is_409()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var dry = await admin.TryAsync("deneme", ExcelTestData.Xlsx(Headers, ["H1", ""]));

        using var response = await admin.PostAsync(
            $"/api/excel/imports/deneme?commit=true&expectedHash={dry.FileHash}", ExcelTestData.Upload(ExcelTestData.Xlsx(Headers, ["H2", ""])), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!;
        Assert.Equal(ImportRun.HashMismatchMessage, problem.Title);
        Assert.Equal("expectedHash", problem.Extensions["field"]?.ToString());
    }

    [Fact]
    public async Task A_second_write_while_one_runs_is_409()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var file = ExcelTestData.Xlsx(Headers, ["S1", ""]);
        var dry = await admin.TryAsync("deneme", file);
        factory.Template.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Template.Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var first = admin.PostAsync($"/api/excel/imports/deneme?commit=true&expectedHash={dry.FileHash}", ExcelTestData.Upload(file), Ct);
            await factory.Template.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            using var second = await admin.PostAsync($"/api/excel/imports/deneme?commit=true&expectedHash={dry.FileHash}", ExcelTestData.Upload(file), Ct);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Equal(ImportRun.BusyMessage, (await second.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!.Title);

            // A dry run is not locked.
            Assert.Equal(1, (await admin.TryAsync("deneme", file)).Created);

            factory.Template.Hold.SetResult();
            using var done = await first;
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        }
        finally
        {
            factory.Template.Hold?.TrySetResult();
            factory.Template.Hold = null;
        }
    }

    [Fact]
    public async Task A_file_over_forty_megabytes_is_413_in_turkish()
    {
        var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.PostAsync("/api/excel/imports/deneme?commit=false", ExcelTestData.Upload(new byte[41 * 1024 * 1024]), Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("Dosya 40 MB'tan büyük; dosyayı bölün.", (await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!.Title);
    }

    [Fact]
    public async Task A_file_that_is_not_excel_and_a_missing_file_are_400_in_turkish()
    {
        var admin = await factory.SignedInAsAdministratorAsync();

        using var csv = await admin.PostAsync("/api/excel/imports/deneme?commit=false", ExcelTestData.Upload("Kod;Not\nA;B\n"u8.ToArray(), "dosya.csv"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, csv.StatusCode);
        Assert.Equal("Dosya Excel (.xlsx) biçiminde değil.", (await csv.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct))!.Errors["file"].Single());

        using var empty = await admin.PostAsync("/api/excel/imports/deneme?commit=false", null, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("Bir Excel (.xlsx) dosyası seçin.", (await empty.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct))!.Errors["file"].Single());

        using var noHeader = await admin.PostAsync(
            "/api/excel/imports/deneme?commit=false", ExcelTestData.Upload(ExcelTestData.Xlsx(["Başka"], ["x"])), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, noHeader.StatusCode);
        Assert.StartsWith("Gerekli sütun yok: Kod", (await noHeader.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct))!.Errors["file"].Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_error_report_lists_every_invalid_row()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var file = ExcelTestData.Xlsx(Headers, ["E1", ""], ["BAD1", "x"], ["E1", ""]);

        using var response = await admin.PostAsync("/api/excel/imports/deneme/error-report", ExcelTestData.Upload(file), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(["Satır", "Sütun", "Neden", "Kod", "Not"], rows[0]);
        Assert.Equal(["3", "Kod", "Kötü kod.", "BAD1", "x"], rows[1]);
        Assert.Equal("4", rows[2][0]);
        Assert.StartsWith("2. satırla aynı", rows[2][2], StringComparison.Ordinal);
    }


    [Fact]
    public async Task An_export_writes_one_audit_line_with_the_user_list_and_rows_but_no_content()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (user, client) = await factory.SignedInWithAsync(admin, "excel-iz", FakeImportTemplate.Export, FakeExportSource.View);
        factory.Export.Rows = 3;

        using var response = await client.GetAsync("/api/excel/exports/deneme-liste?q=gizli-arama", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var line = Assert.Single(factory.Logs.Lines, l => l.StartsWith("Excel export deneme-liste", StringComparison.Ordinal) && l.Contains(user.Id.ToString(), StringComparison.Ordinal));
        Assert.Contains("3 rows", line, StringComparison.Ordinal);
        Assert.Contains("filters q", line, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains("gizli-arama", StringComparison.Ordinal) || l.Contains("@SUM", StringComparison.Ordinal));
    }
    [Fact]
    public async Task An_export_over_100_000_rows_is_400_and_one_at_the_limit_is_written()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(admin, "excel-disa", FakeImportTemplate.Export, FakeExportSource.View);

        factory.Export.Rows = ExcelLimits.MaxRows + 1;
        using var tooMany = await client.GetAsync("/api/excel/exports/deneme-liste", Ct);
        factory.Export.Rows = 3;
        using var three = await client.GetAsync("/api/excel/exports/deneme-liste", Ct);
        var (_, exportOnly) = await factory.SignedInWithAsync(admin, "excel-yalniz-disa", FakeImportTemplate.Export);
        using var noView = await exportOnly.GetAsync("/api/excel/exports/deneme-liste", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        var problem = await tooMany.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct);
        Assert.Equal(ExportEngine.TooManyRows, Assert.Single(problem!.Errors["filter"]));
        Assert.Equal(HttpStatusCode.OK, three.StatusCode);
        var rows = ExcelTestData.ReadSheet(await three.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(["Kod", "Not"], rows[0]);
        Assert.Equal(["=1+1", "@SUM(A1)"], rows[1]);
        Assert.Equal(4, rows.Count);
        Assert.Equal(HttpStatusCode.Forbidden, noView.StatusCode);
    }
}

/// <summary>A list of <see cref="Rows"/> rows, read in pages of 500; its first row holds formula-like text.</summary>
internal sealed class FakeExportSource : IExportSource
{
    public const string View = "Test.Fake.View";

    public int Rows { get; set; } = 3;

    public string Key => "deneme-liste";

    public string Title => "Deneme listesi";

    public string ExportPermission => FakeImportTemplate.Export;

    public string ViewPermission => View;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([new ExcelColumn("Kod", ExcelColumnKind.Code), new ExcelColumn("Not")]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IReadOnlyList<object?>>>([.. Enumerable.Range(skip, Math.Max(0, Math.Min(take, Rows - skip)))
            .Select(i => (IReadOnlyList<object?>)(i == 0 ? ["=1+1", "@SUM(A1)"] : [$"K{i}", null]))]);
}

/// <summary>Keeps every log line the host writes (the robustness tests check no file content is logged).</summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> lines = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (lines)
            {
                return [.. lines];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (owner.lines)
            {
                owner.lines.Add(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
            }
        }
    }
}

/// <summary>The fake-template API with one Excel slot and a short wait, to see the process-wide gate refuse.</summary>
public sealed class OneSlotExcelApiFactory : FakeTemplateApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton(new ExcelWorkGate(1, TimeSpan.FromMilliseconds(200)))));
    }
}

/// <summary>Excel reads and exports share a few process-wide slots (issue 13 fix round, platform I3).</summary>
public sealed class ExcelWorkGateEndpointTests(OneSlotExcelApiFactory factory) : IClassFixture<OneSlotExcelApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Excel_work_beyond_the_slots_is_told_the_system_is_busy()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var file = ExcelTestData.Xlsx(["Kod", "Not"], ["G1", ""]);
        var dry = await admin.TryAsync("deneme", file);
        factory.Template.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Template.Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var write = admin.PostAsync($"/api/excel/imports/deneme?commit=true&expectedHash={dry.FileHash}", ExcelTestData.Upload(file), Ct);
            await factory.Template.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            using var tried = await admin.PostAsync("/api/excel/imports/deneme?commit=false", ExcelTestData.Upload(file), Ct);
            using var exported = await admin.GetAsync("/api/excel/exports/deneme-liste", Ct);

            foreach (var refused in new[] { tried, exported })
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
                Assert.Equal("Sistem meşgul, biraz sonra tekrar deneyin.", (await refused.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!.Title);
            }

            factory.Template.Hold.SetResult();
            using var done = await write;
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
            Assert.Equal(1, (await admin.TryAsync("deneme", file)).Created);
        }
        finally
        {
            factory.Template.Hold?.TrySetResult();
            factory.Template.Hold = null;
        }
    }
}
