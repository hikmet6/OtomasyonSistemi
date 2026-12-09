using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

/// <summary>
/// "Excel'e aktar" for Cariler (issue 13): the party list's own query (<see cref="PartyEndpoints.Query"/>, the same
/// <c>q</c> and <c>role</c>) with the template's columns. Without <see cref="PartiesPermissions.PartiesDetails"/> the
/// KVKK columns are not in the file at all, and a search does not match on them.
/// </summary>
internal sealed class PartyExportSource(PartiesDbContext db) : IExportSource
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

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. new PartyImportTemplate(db, null!).Columns
            .Select(c => new ExportColumn(c, Personal.Contains(c.Header) ? PartiesPermissions.PartiesDetails : null))]);

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var details = await context.Permissions.HasAsync(PartiesPermissions.PartiesDetails, cancellationToken);
        var (query, _, _) = PartyEndpoints.Query(context.Text("q"), context.Text("role"), details, db);
        if (query is null)
        {
            return [];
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
