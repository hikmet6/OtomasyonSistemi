using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

/// <summary>
/// "Excel'e aktar" for Cariler (issue 13): the party list's own query (<see cref="PartyEndpoints.Query"/>, the same
/// <c>q</c> and <c>role</c>) with the template's columns. Without the details or the manage permission (the screen's
/// KVKK rule, <see cref="PartyImportTemplate.SeesPersonalAsync"/>) the KVKK columns are not in the file at all, and a
/// search does not match on them. A bad <c>role</c> or a too-short <c>q</c> is refused with 400, as on the screen.
/// All the pages are read in one SNAPSHOT transaction (ADR 0013).
/// </summary>
internal sealed class PartyExportSource(PartiesDbContext db, SnapshotReads<PartiesDbContext> snapshot) : IExportSource
{
    private static readonly HashSet<string> Personal =
    [
        PartyImportTemplate.TaxNumberColumn, PartyImportTemplate.TaxOfficeColumn, PartyImportTemplate.PhoneColumn,
        PartyImportTemplate.EmailColumn, PartyImportTemplate.AddressColumn,
    ];

    public string Key => "cariler";

    public string Title => "Cariler";

    public string ExportPermission => PartiesPermissions.PartiesExport;

    public string ViewPermission => PartiesPermissions.PartiesView;

    /// <summary>The personal columns carry the details key only for a caller who may not see them, so the engine drops them.</summary>
    public async Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken)
    {
        var personal = await PartyImportTemplate.SeesPersonalAsync(context.Permissions, cancellationToken);
        return [.. new PartyImportTemplate(db, null!, null!).Columns
            .Select(c => new ExportColumn(c, !personal && Personal.Contains(c.Header) ? PartiesPermissions.PartiesDetails : null))];
    }

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, () => RowsAsync(context, skip, take, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var details = await PartyImportTemplate.SeesPersonalAsync(context.Permissions, cancellationToken);
        var (query, field, message) = PartyEndpoints.Query(context.Text("q"), context.Text("role"), details, db);
        if (query is null)
        {
            throw ExportContext.Refused(field!, message);
        }

        var page = await query.Skip(skip).Take(take).ToListAsync(cancellationToken);
        return [.. page.Select(p => (IReadOnlyList<object?>)
        [
            p.Code, p.Title, p.Kind == PartyKind.Individual ? "Şahıs" : "Firma", p.IsCustomer, p.IsSupplier,
            details ? p.TaxNumber : null, details ? p.TaxOffice : null, details ? p.Phone : null, details ? p.Email : null, details ? p.Address : null,
            p.IsActive,
        ])];
    }
}
