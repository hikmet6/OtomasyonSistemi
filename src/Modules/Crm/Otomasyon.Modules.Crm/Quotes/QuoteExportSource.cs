using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>
/// "Excel'e aktar" of Teklifler: the list's own query with its filters (<c>q</c>, <c>state</c>, <c>partyId</c>, <c>preparedBy</c>,
/// <c>from</c>, <c>to</c>), every page from one SNAPSHOT (ADR 0013). Each currency has columns of its own: amounts of two are never
/// in one column. Whoever may see quotes sees their prices, so no column hangs on another permission.
/// </summary>
internal sealed class QuoteExportSource(QuoteListReader reader, SnapshotReads<CrmDbContext> snapshot) : IExportSource
{
    public string Key => "teklifler";

    public string Title => "Teklifler";

    public string ExportPermission => CrmPermissions.QuotesExport;

    public string ViewPermission => CrmPermissions.QuotesView;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Teklif no", ExcelColumnKind.Code), new ExcelColumn("Revizyon", ExcelColumnKind.Integer), new ExcelColumn("Tarih", ExcelColumnKind.Date),
            new ExcelColumn("Müşteri"), new ExcelColumn("Konu"), new ExcelColumn("Geçerlilik", ExcelColumnKind.Date), new ExcelColumn("Durum"),
            new ExcelColumn("Süresi doldu", ExcelColumnKind.Boolean), new ExcelColumn("Kayıp nedeni"),
            .. QuoteMath.Currencies.SelectMany(currency => new ExportColumn[]
            {
                new ExcelColumn($"KDV matrahı ({Shown(currency)})", ExcelColumnKind.Number), new ExcelColumn($"Genel toplam ({Shown(currency)})", ExcelColumnKind.Number),
            }),
            new ExcelColumn("Hazırlayan"),
        ]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var filter = new QuoteListFilter(
            context.Text("q"), context.Enum<QuoteListState>("state") ?? QuoteListState.All, context.Id("partyId"), context.Id("preparedBy"), context.Date("from"), context.Date("to"));
        return filter.Check() is { } problem
            ? throw ExportContext.Refused(problem.Field, problem.Message)
            : snapshot.PageAsync(take, async () => [.. (await reader.PageAsync(filter, skip, take, cancellationToken)).Select(Row)], cancellationToken);
    }

    private static IReadOnlyList<object?> Row(QuoteListItem quote) =>
    [
        quote.Code, quote.RevisionNo, quote.QuoteDate, quote.PartyTitle, quote.Subject, quote.ValidUntil, QuoteTexts.StatusOf(quote.Status), quote.Expired,
        quote.LossReason is { } reason ? QuoteTexts.LossReasonOf(reason) : null,
        .. QuoteMath.Currencies.SelectMany(currency =>
        {
            var amount = quote.Amounts.FirstOrDefault(a => a.Currency == currency);
            return new object?[] { amount?.Base, amount?.Grand };
        }),
        quote.CreatedByName,
    ];

    private static string Shown(string currency) => currency == "TRY" ? "TL" : currency;
}
