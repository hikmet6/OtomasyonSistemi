using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.Modules.Reporting.Movements;

/// <summary>
/// Hareket Geçmişi (issue 15): the movements at the locations the user may see, the latest first. Each read has two
/// steps (K8): a thin page of keys over the filters, then the details of that page alone (names of users, parties and
/// locations from the modules' contracts, cards from the catalog), so a deep page or the Excel file's long run costs
/// the keys only. A constant number of queries per page.
/// </summary>
internal sealed partial class MovementQueries(
    ReportingDbContext db, ReportAccess access, IUserDirectory users, IPartyDirectory parties, IProductCatalog catalog)
{
    /// <summary>How many lines of a movement the list names; the rest is "+n kalem".</summary>
    public const int SummaryLines = 3;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Liste: one row per movement.</summary>
    public async Task<MovementList> ListAsync(ReportQuery query, CancellationToken cancellationToken, int maxTake = ReportLimits.MaxTake)
    {
        var filter = MovementFilter.Read(query);
        var (skip, take) = query.Page(maxTake);
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        var headers = await HeadersAsync(filter, scope, cancellationToken);
        if (headers is null)
        {
            return new MovementList([], 0, false);
        }

        var counted = await headers.Take(ReportLimits.MovementTotalCap + 1).CountAsync(cancellationToken);
        var ids = await headers
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.MovementId)
            .Skip(skip)
            .Take(take)
            .Select(m => m.MovementId)
            .ToListAsync(cancellationToken);
        return new MovementList(await RowsAsync(ids, cancellationToken), Math.Min(counted, ReportLimits.MovementTotalCap), counted > ReportLimits.MovementTotalCap);
    }

    /// <summary>The users who wrote a movement at a location the caller may see, by name: the user filter's choices.</summary>
    public async Task<IReadOnlyList<MovementUserInfo>> UsersAsync(CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(null, cancellationToken);
        if (scope.None)
        {
            return [];
        }

        var movements = db.Movements.Where(m => m.CreatedBy != null);
        if (!scope.All)
        {
            var visible = scope.Nullable;
            movements = movements.Where(m => visible.Contains(m.BranchId));
        }

        var ids = await movements.Select(m => m.CreatedBy!.Value).Distinct().ToListAsync(cancellationToken);
        var names = await users.FindManyAsync(ids, cancellationToken);
        return [.. names.Values
            .Select(u => new MovementUserInfo(u.Id, u.UserName, u.FullName))
            .OrderBy(u => u.FullName, StringComparer.Create(Turkish, ignoreCase: true))
            .ThenBy(u => u.UserName, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The movements the filters keep, at the visible locations; null when nothing can match (no access, an unknown
    /// document code). Card and bin filters ask for a line of the movement; the rest are the header's.
    /// </summary>
    private async Task<IQueryable<MovementRecord>?> HeadersAsync(MovementFilter filter, ReportScope scope, CancellationToken cancellationToken)
    {
        if (scope.None)
        {
            return null;
        }

        IQueryable<MovementRecord> query = db.Movements;
        if (!scope.All)
        {
            var visible = scope.Nullable;
            query = query.Where(m => visible.Contains(m.BranchId));
        }

        if (filter.BranchId is { } branchId)
        {
            query = query.Where(m => m.BranchId == branchId);
        }

        if (filter.ProductId is { } productId)
        {
            query = query.Where(m => db.MovementLines.Any(l => l.MovementId == m.MovementId && l.ProductId == productId));
        }

        if (filter.BinId is { } binId)
        {
            query = query.Where(m => db.MovementLines.Any(l => l.MovementId == m.MovementId && (l.FromBinId == binId || l.ToBinId == binId)));
        }

        if (await DocumentsAsync(filter, cancellationToken) is { } documents)
        {
            if (documents.Count == 0)
            {
                return null;
            }

            var documentIds = documents.Select(d => d.Id).ToList();
            query = query.Where(m => documentIds.Contains(m.DocumentId));
        }

        if (filter.DocumentKind is { } documentKind)
        {
            query = query.Where(m => m.DocumentKind == documentKind);
        }

        if (filter.DocumentId is { } documentId)
        {
            query = query.Where(m => m.DocumentId == documentId);
        }

        if (filter.UserId is { } userId)
        {
            query = query.Where(m => m.CreatedBy == userId);
        }

        if (filter.PartyId is { } partyId)
        {
            query = query.Where(m => m.PartyId == partyId);
        }

        if (filter.Kind is { } kind)
        {
            query = query.Where(m => m.Kind == kind);
        }

        if (filter.Start is { } start)
        {
            query = query.Where(m => m.CreatedAt >= start);
        }

        if (filter.End is { } end)
        {
            query = query.Where(m => m.CreatedAt < end);
        }

        return query;
    }

    /// <summary>The documents a typed code names (K4), looked up in <c>reporting.Documents</c>; null when no code was typed.</summary>
    private async Task<List<DocumentRecord>?> DocumentsAsync(MovementFilter filter, CancellationToken cancellationToken) =>
        filter.DocumentCode is not { } code ? null : await db.Documents.Where(d => d.Code == code).ToListAsync(cancellationToken);

    /// <summary>The page's rows, in the order of <paramref name="ids"/>.</summary>
    private async Task<List<MovementRow>> RowsAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var headers = await db.Movements.Where(m => ids.Contains(m.MovementId)).ToDictionaryAsync(m => m.MovementId, cancellationToken);
        var firstLines = await db.MovementLines
            .Where(l => ids.Contains(l.MovementId) && l.LineNo <= SummaryLines)
            .Select(l => new { l.MovementId, l.LineNo, l.ProductId, l.Quantity })
            .ToListAsync(cancellationToken);
        var products = await catalog.FindManyAsync([.. firstLines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var names = await users.FindManyAsync([.. headers.Values.Select(m => m.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        var partyNames = await parties.FindManyAsync([.. headers.Values.Select(m => m.PartyId).OfType<Guid>().Distinct()], cancellationToken);
        var codes = await access.CodesAsync(cancellationToken);
        var linesOf = firstLines.ToLookup(l => l.MovementId);

        return [.. ids.Where(headers.ContainsKey).Select(id =>
        {
            var m = headers[id];
            var summary = string.Join(", ", linesOf[id].OrderBy(l => l.LineNo).Select(l =>
            {
                var card = products.GetValueOrDefault(l.ProductId);
                return $"{card?.Designation ?? "?"} ({MovementTexts.Quantity(l.Quantity, card is null ? null : units.GetValueOrDefault(card.BaseUnitId))})";
            }));
            if (m.LineCount > SummaryLines)
            {
                summary += $" +{m.LineCount - SummaryLines} kalem";
            }

            var user = m.CreatedBy is { } by ? names.GetValueOrDefault(by) : null;
            var party = m.PartyId is { } partyId ? partyNames.GetValueOrDefault(partyId) : null;
            return new MovementRow(
                m.MovementId,
                m.CreatedAt,
                (int)m.Kind,
                MovementTexts.KindName(m.Kind),
                m.Reason,
                m.Note,
                m.CreatedBy,
                user?.FullName,
                m.PartyId,
                party?.Code,
                party?.Name,
                (int)m.DocumentKind,
                m.DocumentId,
                MovementTexts.DocumentLabel(m.DocumentKind, m.DocumentId, m.DocumentCode),
                MovementTexts.DocumentLink(m.DocumentKind, m.DocumentId),
                m.BranchId,
                m.BranchId is { } branch ? codes.GetValueOrDefault(branch) : null,
                m.LineCount,
                summary,
                m.ReversesMovementId,
                m.ReversedByMovementId);
        })];
    }
}
