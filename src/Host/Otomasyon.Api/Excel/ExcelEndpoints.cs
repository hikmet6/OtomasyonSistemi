using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.Api.Excel;

/// <summary>Checks permissions for the signed-in user on the request's channel (ADR 0004), as endpoint policies do.</summary>
internal sealed class HttpImportPermissions(IHttpContextAccessor accessor, IAuthorizationService authorization) : IImportPermissions
{
    public async Task<bool> HasAsync(string permissionKey, CancellationToken cancellationToken = default) =>
        accessor.HttpContext?.User is { } user
        && (await authorization.AuthorizeAsync(user, PermissionPolicy.For(permissionKey))).Succeeded;
}

/// <summary>
/// The Excel import endpoints (issue 13, ADR 0011). Templates come from DI (each module registers its own); the route
/// names one by key, so its permission is checked inside the request, on the same channel rules as endpoint policies.
/// A template the caller may not use is missing from the list and answers 403; an unknown key answers 404.
/// </summary>
internal static class ExcelEndpoints
{
    public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string NoFile = ImportTexts.NotExcel;
    public const string FileTooLarge = ImportTexts.FileTooLarge;
    public const string Forbidden = "Bu şablonu kullanma izniniz yok.";
    public const string ExportForbidden = "Bu listeyi Excel'e aktarma izniniz yok.";

    /// <summary>Room for the multipart envelope around a 40 MB file.</summary>
    private const long RequestLimit = ExcelLimits.MaxFileBytes + (1024 * 1024);

    public static void Map(IEndpointRouteBuilder api)
    {
        var excel = api.MapGroup("/excel");
        excel.MapGet("/templates", ListAsync);
        excel.MapGet("/templates/{key}/file", TemplateFileAsync);
        excel.MapPost("/imports/{key}", ImportAsync)
            .WithMetadata(new RequestSizeLimitAttribute(RequestLimit), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = RequestLimit });
        excel.MapPost("/imports/{key}/error-report", ErrorReportAsync)
            .WithMetadata(new RequestSizeLimitAttribute(RequestLimit), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = RequestLimit });
    }

    /// <summary>
    /// "Excel'e aktar" (issue 13): GET /api/excel/exports/{key}?&lt;the list screen's filters&gt;. Needs the source's export
    /// permission and the list's own view permission; at most 100,000 rows, else 400.
    /// </summary>
    public static void MapExports(IEndpointRouteBuilder api)
    {
        var excel = api.MapGroup("/excel");
        excel.MapGet("/exports", ExportsAsync);
        excel.MapGet("/exports/{key}", ExportAsync);
    }

    private static async Task<IResult> ExportsAsync(IEnumerable<IExportSource> sources, IImportPermissions permissions, CancellationToken cancellationToken)
    {
        var list = new List<ExportInfo>();
        foreach (var source in sources)
        {
            if (await permissions.HasAsync(source.ExportPermission, cancellationToken) && await permissions.HasAsync(source.ViewPermission, cancellationToken))
            {
                list.Add(new ExportInfo(source.Key, source.Title));
            }
        }

        return Results.Ok(list);
    }

    private static async Task<IResult> ExportAsync(
        string key, HttpRequest request, IEnumerable<IExportSource> sources, IImportPermissions permissions, ExportEngine engine, TimeProvider clock,
        ExcelWorkGate gate, ICurrentUser currentUser, ILogger<ExportEngine> logger, CancellationToken cancellationToken)
    {
        var source = sources.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
        if (source is null)
        {
            return Results.NotFound();
        }

        if (!await permissions.HasAsync(source.ExportPermission, cancellationToken) || !await permissions.HasAsync(source.ViewPermission, cancellationToken))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: ExportForbidden);
        }

        using var slot = await gate.EnterAsync(cancellationToken);
        if (slot is null)
        {
            return SystemBusy();
        }

        ExportRun run;
        try
        {
            run = await engine.RunAsync(source, new ExportContext(permissions, Parameters(request)), cancellationToken);
        }
        catch (ExportRefusedException refused)
        {
            return refused.Status == StatusCodes.Status400BadRequest
                ? Validation(refused.Field, refused.Message)
                : Results.Problem(statusCode: refused.Status, title: refused.Message);
        }

        if (run.Status == ExportRunStatus.TooManyRows)
        {
            return Validation("filter", ExportEngine.TooManyRows);
        }

        // The export's audit line (fix round, platform I5; ADR 0011): who took which list, how many rows, which columns
        // were left out. No cell content and no filter text (a search may be a name or a tax number).
        logger.LogInformation(
            "Excel export {Source} by {UserId}: {Rows} rows, filters {Filters}, hidden columns {Hidden}",
            source.Key, currentUser.UserId, run.Rows, string.Join(",", Parameters(request).Keys.Order(StringComparer.Ordinal)),
            string.Join(",", run.Hidden ?? []));
        var day = IstanbulTime.DayOf(clock.GetUtcNow()).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return Results.File(run.File!, ExcelContentType, $"{source.Title} {day}.xlsx");
    }

    private static async Task<IResult> ListAsync(IEnumerable<IImportTemplate> templates, IImportPermissions permissions, CancellationToken cancellationToken)
    {
        var list = new List<ImportTemplateInfo>();
        foreach (var template in templates)
        {
            var canImport = await permissions.HasAsync(template.ImportPermission, cancellationToken);
            var canExport = template.ExportPermission is { } export && await permissions.HasAsync(export, cancellationToken);
            if (!canImport && !canExport)
            {
                continue;
            }

            list.Add(new ImportTemplateInfo(
                template.Key,
                template.Title,
                [.. template.Columns.Select(column => new ImportColumnInfo(column.Header, column.Required, column.Description, column.Example, column.IsKey, column.Aliases))],
                canImport,
                canExport,
                template.SupportsUpdate,
                template.Parameter,
                template.ExportKey));
        }

        return Results.Ok(list);
    }

    private static async Task<IResult> TemplateFileAsync(
        string key, HttpRequest request, IEnumerable<IImportTemplate> templates, IImportPermissions permissions, CancellationToken cancellationToken)
    {
        var (template, refusal) = await FindAsync(key, templates, permissions, cancellationToken);
        if (template is null)
        {
            return refusal!;
        }

        IReadOnlyList<ExcelColumn> columns;
        try
        {
            columns = await template.ColumnsAsync(Parameters(request), cancellationToken);
        }
        catch (ImportParameterException exception)
        {
            return Validation("parameter", exception.Message);
        }

        using var builder = new ExcelBuilder();
        builder.AddSheet(template.Title, columns);
        builder.AddGuide(columns, template.Title, exampleRow: true, template.GuideNotes);
        return Results.File(builder.ToArray(), ExcelContentType, $"{template.Title}.xlsx");
    }

    private static async Task<IResult> ImportAsync(
        string key,
        bool? commit,
        string? mode,
        string? expectedHash,
        HttpRequest request,
        IEnumerable<IImportTemplate> templates,
        IImportPermissions permissions,
        ImportEngine engine,
        ICompanyDirectory companies,
        ICurrentUser currentUser,
        IHostApplicationLifetime lifetime,
        ExcelWorkGate gate,
        CancellationToken cancellationToken)
    {
        var (template, refusal) = await FindAsync(key, templates, permissions, cancellationToken);
        if (template is null)
        {
            return refusal!;
        }

        var (file, fileRefusal) = await ReadFileAsync(request, cancellationToken);
        if (file is null)
        {
            return fileRefusal!;
        }

        await using (file)
        {
            var importMode = string.Equals(mode, "update", StringComparison.OrdinalIgnoreCase) ? ImportMode.AddAndUpdate : ImportMode.AddOnly;

            // Once writing starts only the host's shutdown stops it, not the browser going away (issue 13 fix round).
            var importRequest = new ImportRequest(
                importMode, commit == true, expectedHash, await companies.GetCompanyIdAsync(cancellationToken), currentUser.UserId,
                permissions, Parameters(request), lifetime.ApplicationStopping);
            using var slot = await gate.EnterAsync(cancellationToken);
            if (slot is null)
            {
                return SystemBusy();
            }

            ImportRun run;
            try
            {
                run = await engine.RunAsync(template, file, importRequest, cancellationToken);
            }
            catch (ImportParameterException exception)
            {
                return Validation("parameter", exception.Message);
            }

            return run.Status switch
            {
                ImportRunStatus.Done => Results.Ok(run.Report),
                // The page tells a changed file by the field, not by the text (fix round, platform N3).
                ImportRunStatus.HashMismatch => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict, title: run.Error, extensions: new Dictionary<string, object?> { ["field"] = "expectedHash" }),
                ImportRunStatus.Busy =>
                    Results.Problem(statusCode: StatusCodes.Status409Conflict, title: run.Error),
                _ => Validation("file", run.Error!),
            };
        }
    }

    private static async Task<IResult> ErrorReportAsync(
        string key,
        string? mode,
        HttpRequest request,
        IEnumerable<IImportTemplate> templates,
        IImportPermissions permissions,
        ImportEngine engine,
        ICompanyDirectory companies,
        ICurrentUser currentUser,
        ExcelWorkGate gate,
        CancellationToken cancellationToken)
    {
        var (template, refusal) = await FindAsync(key, templates, permissions, cancellationToken);
        if (template is null)
        {
            return refusal!;
        }

        var (file, fileRefusal) = await ReadFileAsync(request, cancellationToken);
        if (file is null)
        {
            return fileRefusal!;
        }

        await using (file)
        {
            var importMode = string.Equals(mode, "update", StringComparison.OrdinalIgnoreCase) ? ImportMode.AddAndUpdate : ImportMode.AddOnly;
            var importRequest = new ImportRequest(
                importMode, false, null, await companies.GetCompanyIdAsync(cancellationToken), currentUser.UserId, permissions, Parameters(request));
            using var slot = await gate.EnterAsync(cancellationToken);
            if (slot is null)
            {
                return SystemBusy();
            }

            ImportRun run;
            try
            {
                run = await engine.RunAsync(template, file, importRequest, cancellationToken);
            }
            catch (ImportParameterException exception)
            {
                return Validation("parameter", exception.Message);
            }

            if (run.Status != ImportRunStatus.Done)
            {
                return Validation("file", run.Error!);
            }

            var bytes = ImportReportWorkbook.Build(template.Title, run.Sheet!, run.AllIssues);
            return Results.File(bytes, ExcelContentType, $"{template.Title} hata raporu.xlsx");
        }
    }

    private static async Task<(IImportTemplate? Template, IResult? Refusal)> FindAsync(
        string key, IEnumerable<IImportTemplate> templates, IImportPermissions permissions, CancellationToken cancellationToken)
    {
        var template = templates.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));
        if (template is null)
        {
            return (null, Results.NotFound());
        }

        return await permissions.HasAsync(template.ImportPermission, cancellationToken)
            ? (template, null)
            : (null, Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: Forbidden));
    }

    /// <summary>The single uploaded file, copied to memory (at most 40 MB), or the Turkish refusal.</summary>
    private static async Task<(MemoryStream? File, IResult? Refusal)> ReadFileAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > RequestLimit)
        {
            return (null, TooLarge());
        }

        if (!request.HasFormContentType)
        {
            return (null, Validation("file", NoFile));
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or BadHttpRequestException)
        {
            return (null, exception is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } || request.ContentLength > ExcelLimits.MaxFileBytes
                ? TooLarge()
                : Validation("file", NoFile));
        }

        var upload = form.Files.Count == 1 ? form.Files[0] : form.Files.GetFile("file");
        if (upload is null || upload.Length == 0)
        {
            return (null, Validation("file", NoFile));
        }

        if (upload.Length > ExcelLimits.MaxFileBytes)
        {
            return (null, TooLarge());
        }

        var memory = new MemoryStream((int)upload.Length);
        await using (var source = upload.OpenReadStream())
        {
            await source.CopyToAsync(memory, cancellationToken);
        }

        memory.Position = 0;
        return (memory, null);
    }

    private static IResult SystemBusy() => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: ExcelWorkGate.BusyMessage);

    private static IResult TooLarge() => Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: FileTooLarge);

    private static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static Dictionary<string, string> Parameters(HttpRequest request) =>
        request.Query.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase);
}
