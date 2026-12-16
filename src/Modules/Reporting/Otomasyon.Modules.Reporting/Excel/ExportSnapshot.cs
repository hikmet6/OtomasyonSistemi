using System.Data;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.Modules.Reporting.Excel;

/// <summary>
/// One SNAPSHOT transaction around all the pages of one report export (review 15, I-1). Each page is its own statement,
/// and without it each would see the list as it stands at that moment: a movement posted during the export pushes the
/// older rows down a page (a row twice), and a sale that empties a balance pulls the later rows up (a row missing). In
/// the transaction every page reads the list as it stood at the first read, so the file is one consistent list, whatever
/// is posted meanwhile. Readers take no locks under SNAPSHOT, so postings are not held up. The transaction ends after
/// the last page, or with the request (the context is scoped to it). The database allows it from the
/// <c>AllowSnapshotExports</c> migration on; the screens' reads keep the default isolation.
/// </summary>
internal sealed class ExportSnapshot(ReportingDbContext db)
{
    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadAsync(
        int take, Func<Task<IReadOnlyList<IReadOnlyList<object?>>>> read, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            await db.Database.BeginTransactionAsync(IsolationLevel.Snapshot, cancellationToken);
        }

        var page = await ReportExport.CheckedAsync(read);
        if (page.Count < take && db.Database.CurrentTransaction is { } transaction)
        {
            await transaction.CommitAsync(cancellationToken);
            await transaction.DisposeAsync();
        }

        return page;
    }
}
