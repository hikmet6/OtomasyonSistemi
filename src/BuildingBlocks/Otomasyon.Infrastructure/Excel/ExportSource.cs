using System.Globalization;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>
/// One export column. A column with a <see cref="Permission"/> (price, cost, the KVKK fields) is left out of the file
/// altogether for a user without it: not written blank, not there.
/// </summary>
public sealed record ExportColumn(ExcelColumn Column, string? Permission = null)
{
    public static implicit operator ExportColumn(ExcelColumn column) => new(column);
}

/// <summary>
/// The caller's permissions and the list screen's filters (the query string, as the screen sends it). A filter that is
/// there but cannot be read (a bad id, flag, number or choice) refuses the export with 400, as the screen's list does,
/// instead of quietly exporting the unfiltered list (issue 13 fix round, platform M3).
/// </summary>
public sealed class ExportContext(IImportPermissions permissions, IReadOnlyDictionary<string, string> parameters)
{
    public IImportPermissions Permissions { get; } = permissions;

    public IReadOnlyDictionary<string, string> Parameters { get; } = parameters;

    public string? Text(string name) => Parameters.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    public Guid? Id(string name) => Read(name, text => Guid.TryParse(text, out var id) ? id : (Guid?)null);

    public bool? Flag(string name) => Read(name, text => bool.TryParse(text, out var flag) ? flag : (bool?)null);

    public decimal? Number(string name) =>
        Read(name, text => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : (decimal?)null);

    public int? Integer(string name) =>
        Read(name, text => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : (int?)null);

    public TEnum? Enum<TEnum>(string name)
        where TEnum : struct, Enum =>
        Read(name, text => System.Enum.TryParse<TEnum>(text, ignoreCase: true, out var value) && System.Enum.IsDefined(value) ? value : (TEnum?)null);

    public DateOnly? Date(string name) =>
        Read(name, text => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : (DateOnly?)null);

    /// <summary>The 400 every export answers to a filter its screen refuses.</summary>
    public static ExportRefusedException Refused(string field, string? message = null) =>
        new(400, message ?? "Süzgeç geçersiz; sayfayı yenileyip yeniden deneyin.", field);

    private T? Read<T>(string name, Func<string, T?> parse)
        where T : struct =>
        Text(name) is not { } text ? null : parse(text.Trim()) ?? throw Refused(name);
}

/// <summary>
/// A list that can be exported to Excel (issue 13, "Excel'e aktar"). A module implements it next to its list screen and
/// reads with the screen's own query: the same filters, the same access rules. Rows are read page by page; each row
/// holds one value per column of <see cref="ColumnsAsync"/>, in order (the engine drops the columns the user may not see).
/// The headers are those of the import template of the same list, so an exported file imports back unchanged.
/// </summary>
public interface IExportSource
{
    string Key { get; }

    /// <summary>The file name's stem and the sheet's name, e.g. "Ürün kartları".</summary>
    string Title { get; }

    string ExportPermission { get; }

    /// <summary>The list's own view permission: exporting needs both (an export permission never replaces it).</summary>
    string ViewPermission { get; }

    int PageSize => 500;

    Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken);

    Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken);
}

/// <summary>An export source whose rows come from a list the source reads whole (small lists: definitions, tables).</summary>
public abstract class ListExportSource : IExportSource
{
    public abstract string Key { get; }

    public abstract string Title { get; }

    public abstract string ExportPermission { get; }

    public abstract string ViewPermission { get; }

    public int PageSize => ExcelLimits.MaxRows + 1;

    public abstract Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken);

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        skip > 0 ? [] : [.. (await RowsAsync(context, cancellationToken)).Take(take)];

    protected abstract Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken);
}

public enum ExportRunStatus
{
    Done = 0,
    TooManyRows = 1,
}

/// <summary>An export's outcome: the file, the rows written, and the headers left out for want of a permission (for the audit line).</summary>
public sealed record ExportRun(ExportRunStatus Status, byte[]? File, int Rows, IReadOnlyList<string>? Hidden = null);

/// <summary>Reads an export source page by page into an <see cref="ExcelBuilder"/>, at most <see cref="ExcelLimits.MaxRows"/> rows.</summary>
public sealed class ExportEngine
{
    public const string TooManyRows = "Çok fazla satır; filtreyi daraltın.";

    public async Task<ExportRun> RunAsync(IExportSource source, ExportContext context, CancellationToken cancellationToken)
    {
        var all = await source.ColumnsAsync(context, cancellationToken);
        var shown = new List<int>();
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Permission is not { } permission || await context.Permissions.HasAsync(permission, cancellationToken))
            {
                shown.Add(i);
            }
        }

        using var builder = new ExcelBuilder();
        var sheet = builder.AddSheet(source.Title, [.. shown.Select(i => all[i].Column)]);
        var pageSize = Math.Clamp(source.PageSize, 1, ExcelLimits.MaxRows + 1);
        var total = 0;
        while (true)
        {
            var take = Math.Min(pageSize, ExcelLimits.MaxRows + 1 - total);
            var page = await source.ReadPageAsync(context, total, take, cancellationToken);
            total += page.Count;
            if (total > ExcelLimits.MaxRows)
            {
                return new ExportRun(ExportRunStatus.TooManyRows, null, total);
            }

            foreach (var row in page)
            {
                sheet.Add([.. shown.Select(i => i < row.Count ? row[i] : null)]);
            }

            if (page.Count < take || take == 0)
            {
                break;
            }
        }

        return new ExportRun(ExportRunStatus.Done, builder.ToArray(), total, [.. all.Where((_, i) => !shown.Contains(i)).Select(c => c.Column.Header)]);
    }
}

/// <summary>A source refuses the request as its list screen would (a bad filter, no access to the location): the status and the Turkish reason.</summary>
public sealed class ExportRefusedException(int status, string message, string field = "filter") : Exception(message)
{
    public int Status { get; } = status;

    public string Field { get; } = field;
}
