using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.Modules.Reporting.Movements;

/// <summary>
/// Hareket Geçmişi (issue 15): the movements at the locations the user may see, either of its two when it is at two (a
/// transfer taken over, T2-06 K15), the latest first, as a list of
/// movements (Liste), of ledger lines (Ayrıntılı Liste) or one movement with its lines. Each read has two steps (K8): a
/// thin page of keys over the filters, then the details of that page alone (names of users, parties and locations from
/// the modules' contracts, cards from the catalog), so a deep page or the Excel file's long run costs the keys only. A
/// constant number of queries per page. Prices follow K2: filled only for the holder of the permission, never on a
/// reversal's line, never in the Liste.
/// </summary>
internal sealed class MovementQueries(
    ReportingDbContext db,
    ReportAccess access,
    IUserDirectory users,
    IPartyDirectory parties,
    IProductCatalog catalog,
    IImportPermissions permissions)
{
    /// <summary>How many lines of a movement the list names; the rest is "+n kalem".</summary>
    public const int SummaryLines = 3;

    public const string NotFoundMessage = "Hareket bulunamadı.";

    private const string DefaultCurrency = "TRY";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Liste: one row per movement.</summary>
    public Task<MovementList> ListAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = MovementFilter.Read(query);
        var (skip, take) = query.Page();
        return ListAsync(filter, skip, take, counted: true, cancellationToken);
    }

    /// <summary>A page of the Liste; the Excel file reads its pages without the total (<paramref name="counted"/> false).</summary>
    public async Task<MovementList> ListAsync(MovementFilter filter, int skip, int take, bool counted, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        var headers = await HeadersAsync(filter, scope, cancellationToken);
        if (headers is null)
        {
            return new MovementList([], 0, false);
        }

        var total = counted ? await headers.Take(ReportLimits.MovementTotalCap + 1).CountAsync(cancellationToken) : 0;
        var ids = await headers
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.MovementId)
            .Skip(skip)
            .Take(take)
            .Select(m => m.MovementId)
            .ToListAsync(cancellationToken);
        return new MovementList(await RowsAsync(ids, cancellationToken), Math.Min(total, ReportLimits.MovementTotalCap), total > ReportLimits.MovementTotalCap);
    }

    /// <summary>
    /// Whether the Liste (or, with <paramref name="lines"/>, the Ayrıntılı Liste) has more than <paramref name="limit"/>
    /// rows: the Excel file refuses such a list before reading it.
    /// </summary>
    public async Task<bool> ExceedsAsync(MovementFilter filter, bool lines, int limit, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (lines)
        {
            var rows = await LinesAsync(filter, scope, cancellationToken);
            return rows is not null && await rows.Take(limit + 1).CountAsync(cancellationToken) > limit;
        }

        var headers = await HeadersAsync(filter, scope, cancellationToken);
        return headers is not null && await headers.Take(limit + 1).CountAsync(cancellationToken) > limit;
    }

    /// <summary>Ayrıntılı Liste: one row per ledger line; the card and bin filters keep lines, not whole movements.</summary>
    public Task<MovementLineList> LinesAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = MovementFilter.Read(query);
        var (skip, take) = query.Page();
        return LinesAsync(filter, skip, take, counted: true, cancellationToken);
    }

    /// <summary>A page of the Ayrıntılı Liste; the Excel file reads its pages without the total (<paramref name="counted"/> false).</summary>
    public async Task<MovementLineList> LinesAsync(MovementFilter filter, int skip, int take, bool counted, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        var lines = await LinesAsync(filter, scope, cancellationToken);
        if (lines is null)
        {
            return new MovementLineList([], 0, false);
        }

        var total = counted ? await lines.Take(ReportLimits.MovementTotalCap + 1).CountAsync(cancellationToken) : 0;
        var ids = await lines
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.MovementId)
            .ThenBy(l => l.LineNo)
            .Skip(skip)
            .Take(take)
            .Select(l => l.LineId)
            .ToListAsync(cancellationToken);
        var records = await db.MovementLines.Where(l => ids.Contains(l.LineId)).ToDictionaryAsync(l => l.LineId, cancellationToken);
        return new MovementLineList(
            await LineRowsAsync([.. ids.Where(records.ContainsKey).Select(id => records[id])], cancellationToken),
            Math.Min(total, ReportLimits.MovementTotalCap),
            total > ReportLimits.MovementTotalCap);
    }

    /// <summary>One movement and a page of its lines, if it is at a location the user may see (else 403; 404 when it is not there).</summary>
    public async Task<MovementDetail> DetailAsync(Guid id, ReportQuery query, CancellationToken cancellationToken)
    {
        var (skip, take) = query.Page();
        var found = await db.Movements
            .Where(m => m.MovementId == id)
            .Select(m => new { m.BranchId, m.ToBranchId, m.Kind, m.DocumentKind, m.ReversedByMovementId, m.LineCount })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ReportRefusedException(StatusCodes.Status404NotFound, NotFoundMessage, "id");
        var scope = await access.ScopeAsync(null, cancellationToken);
        if (!scope.All && !new[] { found.BranchId, found.ToBranchId }.OfType<Guid>().Any(scope.Branches.Contains))
        {
            throw new ReportRefusedException(StatusCodes.Status403Forbidden, ReportRules.NoStockAccessMessage, "id");
        }

        var records = await db.MovementLines
            .Where(l => l.MovementId == id)
            .OrderBy(l => l.LineNo)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
        // A goods receipt movement is undone from its receipt, which keeps the document in step (T2-01, K9), and a transfer's
        // steps are put right on its own screen (T2-06, K3).
        var canReverse = found.Kind != MovementKind.Reversal
            && found.DocumentKind != DocumentKind.GoodsReceipt
            && !MovementTexts.IsCorrectedByTransfer(found.Kind, found.DocumentKind)
            && found.ReversedByMovementId is null
            && found.BranchId is { } branch
            && await permissions.HasAsync(InventoryPermissions.MovementsReverse, cancellationToken)
            && await access.CanOperateAsync(branch, cancellationToken);
        return new MovementDetail(
            (await RowsAsync([id], cancellationToken)).Single(),
            await LineRowsAsync(records, cancellationToken),
            found.LineCount,
            canReverse);
    }

    /// <summary>
    /// The users who wrote a movement at a location the caller may see, by name: the user filter's choices. The sign-in
    /// name only with <c>Identity.Users.View</c>.
    /// </summary>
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
            movements = movements.Where(m => visible.Contains(m.BranchId) || visible.Contains(m.ToBranchId));
        }

        var ids = await movements.Select(m => m.CreatedBy!.Value).Distinct().ToListAsync(cancellationToken);
        var names = await users.FindManyAsync(ids, cancellationToken);
        var showUserName = await permissions.HasAsync(IdentityPermissions.UsersView, cancellationToken);
        return [.. names.Values
            .Select(u => new MovementUserInfo(u.Id, showUserName ? u.UserName : null, u.FullName))
            .OrderBy(u => u.FullName, StringComparer.Create(Turkish, ignoreCase: true))
            .ThenBy(u => u.UserName, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The movements the filters keep, at the visible locations; null when nothing can match (no access, an unknown
    /// document code). Card and bin filters ask for a line of the movement; the rest are the header's.
    /// </summary>
    private async Task<IQueryable<MovementRecord>?> HeadersAsync(MovementFilter filter, ReportScope scope, CancellationToken cancellationToken)
    {
        var documents = await DocumentsAsync(filter, cancellationToken);
        if (scope.None || documents is { Count: 0 })
        {
            return null;
        }

        IQueryable<MovementRecord> query = db.Movements;
        if (!scope.All)
        {
            var visible = scope.Nullable;
            query = query.Where(m => visible.Contains(m.BranchId) || visible.Contains(m.ToBranchId));
        }

        if (filter.BranchId is { } branchId)
        {
            query = query.Where(m => m.BranchId == branchId || m.ToBranchId == branchId);
        }

        if (filter.ProductId is { } productId)
        {
            query = query.Where(m => db.MovementLines.Any(l => l.MovementId == m.MovementId && l.ProductId == productId));
        }

        if (filter.BinId is { } binId)
        {
            query = query.Where(m => db.MovementLines.Any(l => l.MovementId == m.MovementId && (l.FromBinId == binId || l.ToBinId == binId)));
        }

        if (documents is not null)
        {
            // A code names one document: its kind and id together seek the (DocumentKind, DocumentId) index (review 15, M-1).
            if (documents is [var document])
            {
                query = OfDocument(query, document.Kind, document.Id);
            }
            else
            {
                var documentIds = documents.Select(d => d.Id).ToList();
                query = query.Where(m => documentIds.Contains(m.DocumentId));
            }
        }

        if (filter is { DocumentKind: { } namedKind, DocumentId: { } namedId })
        {
            query = OfDocument(query, namedKind, namedId);
        }
        else if (filter.DocumentKind is { } documentKind && !IsNamed(documents, documentKind))
        {
            query = query.Where(m => m.DocumentKind == documentKind);
        }
        else if (filter.DocumentId is { } documentId)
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

    /// <summary>The ledger lines the filters keep, at the visible locations; the same filters as <see cref="HeadersAsync"/>, card and bin on the line itself.</summary>
    private async Task<IQueryable<MovementLineRecord>?> LinesAsync(MovementFilter filter, ReportScope scope, CancellationToken cancellationToken)
    {
        var documents = await DocumentsAsync(filter, cancellationToken);
        if (scope.None || documents is { Count: 0 })
        {
            return null;
        }

        IQueryable<MovementLineRecord> query = db.MovementLines;
        if (!scope.All)
        {
            var visible = scope.Nullable;
            query = query.Where(l => visible.Contains(l.BranchId) || visible.Contains(l.ToBranchId));
        }

        if (filter.BranchId is { } branchId)
        {
            query = query.Where(l => l.BranchId == branchId || l.ToBranchId == branchId);
        }

        if (filter.ProductId is { } productId)
        {
            query = query.Where(l => l.ProductId == productId);
        }

        if (filter.BinId is { } binId)
        {
            query = query.Where(l => l.FromBinId == binId || l.ToBinId == binId);
        }

        if (documents is not null)
        {
            // A code names one document: its kind and id together seek the (DocumentKind, DocumentId) index (review 15, M-1).
            if (documents is [var document])
            {
                query = OfDocument(query, document.Kind, document.Id);
            }
            else
            {
                var documentIds = documents.Select(d => d.Id).ToList();
                query = query.Where(l => documentIds.Contains(l.DocumentId));
            }
        }

        if (filter is { DocumentKind: { } namedKind, DocumentId: { } namedId })
        {
            query = OfDocument(query, namedKind, namedId);
        }
        else if (filter.DocumentKind is { } documentKind && !IsNamed(documents, documentKind))
        {
            query = query.Where(l => l.DocumentKind == documentKind);
        }
        else if (filter.DocumentId is { } documentId)
        {
            query = query.Where(l => l.DocumentId == documentId);
        }

        if (filter.UserId is { } userId)
        {
            query = query.Where(l => l.CreatedBy == userId);
        }

        if (filter.PartyId is { } partyId)
        {
            query = query.Where(l => l.PartyId == partyId);
        }

        if (filter.Kind is { } kind)
        {
            query = query.Where(l => l.Kind == kind);
        }

        if (filter.Start is { } start)
        {
            query = query.Where(l => l.CreatedAt >= start);
        }

        if (filter.End is { } end)
        {
            query = query.Where(l => l.CreatedAt < end);
        }

        return query;
    }

    /// <summary>
    /// The movements of one document. An order's are its own and those that brought goods into its areas under another document, a
    /// transfer taken over for it (T2-08, K14): two seeks of two indexes put together, since either-or in one predicate would
    /// read the ledger through. The kinds of the lines are literals: a filtered index is matched to constants only.
    /// </summary>
    private IQueryable<MovementRecord> OfDocument(IQueryable<MovementRecord> query, DocumentKind kind, Guid id)
    {
        if (!IsOrder(kind))
        {
            return query.Where(m => m.DocumentKind == kind && m.DocumentId == id);
        }

        var ids = db.Movements.Where(m => m.DocumentKind == kind && m.DocumentId == id).Select(m => m.MovementId)
            .Union(IntoOrder(id).Select(l => l.MovementId));
        return query.Where(m => ids.Contains(m.MovementId));
    }

    /// <summary>The ledger lines of one document; of what a transfer brought, only those that went to the order.</summary>
    private IQueryable<MovementLineRecord> OfDocument(IQueryable<MovementLineRecord> query, DocumentKind kind, Guid id)
    {
        if (!IsOrder(kind))
        {
            return query.Where(l => l.DocumentKind == kind && l.DocumentId == id);
        }

        var ids = db.MovementLines.Where(l => l.DocumentKind == kind && l.DocumentId == id).Select(l => l.LineId).Union(IntoOrder(id).Select(l => l.LineId));
        return query.Where(l => ids.Contains(l.LineId));
    }

    private static bool IsOrder(DocumentKind kind) => kind is DocumentKind.Reservation or DocumentKind.CustomerOrder;

    private IQueryable<MovementLineRecord> IntoOrder(Guid id) =>
        db.MovementLines.Where(l => (l.ToDocumentKind == DocumentKind.Reservation || l.ToDocumentKind == DocumentKind.CustomerOrder) && l.ToDocumentId == id);

    /// <summary>
    /// The documents a typed code names (K4), looked up in <c>reporting.Documents</c>; null when no code was typed. With a kind
    /// beside the code only that kind's, when the code names one.
    /// </summary>
    private async Task<List<DocumentRecord>?> DocumentsAsync(MovementFilter filter, CancellationToken cancellationToken)
    {
        if (filter.DocumentCode is not { } code)
        {
            return null;
        }

        var named = await db.Documents.Where(d => d.Code == code).ToListAsync(cancellationToken);
        return filter.DocumentKind is { } kind && IsNamed(named, kind) ? named.FindAll(d => d.Kind == kind) : named;
    }

    /// <summary>
    /// The code names a document of this kind, so the kind says nothing more: asked of each movement as well, it would take away
    /// what came for an order under a transfer (T2-08, K14).
    /// </summary>
    private static bool IsNamed(List<DocumentRecord>? documents, DocumentKind kind) => documents?.Exists(d => d.Kind == kind) == true;

    /// <summary>The page's movements, in the order of <paramref name="ids"/>.</summary>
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
        var names = await NamesAsync(headers.Values.Select(m => m.CreatedBy), headers.Values.Select(m => m.PartyId), cancellationToken);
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

            var party = names.Party(m.PartyId);
            return new MovementRow(
                m.MovementId,
                m.CreatedAt,
                (int)m.Kind,
                MovementTexts.KindName(m.Kind),
                m.Reason,
                m.Note,
                m.CreatedBy,
                names.User(m.CreatedBy),
                m.PartyId,
                party?.Code,
                party?.Name,
                (int)m.DocumentKind,
                m.DocumentId,
                MovementTexts.DocumentLabel(m.DocumentKind, m.DocumentId, m.DocumentCode),
                MovementTexts.DocumentLink(m.DocumentKind, m.DocumentId),
                m.BranchId,
                names.Branch(m.BranchId),
                m.LineCount,
                summary,
                m.ReversesMovementId,
                m.ReversedByMovementId)
            {
                ToBranchId = m.ToBranchId,
                ToBranchCode = names.Branch(m.ToBranchId),
            };
        })];
    }

    /// <summary>The page's ledger lines, in the given order, with the prices the caller may see (K2).</summary>
    private async Task<List<MovementLineRow>> LineRowsAsync(IReadOnlyList<MovementLineRecord> records, CancellationToken cancellationToken)
    {
        if (records.Count == 0)
        {
            return [];
        }

        var products = await catalog.FindManyAsync([.. records.Select(l => l.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync(
            [.. products.Values.Select(p => p.BaseUnitId).Concat(records.Select(l => l.EnteredUnitId).OfType<Guid>()).Distinct()], cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. products.Values.Select(p => p.BrandId).Distinct()], cancellationToken);
        var names = await NamesAsync(records.Select(l => l.CreatedBy), records.Select(l => l.PartyId), cancellationToken);
        var seesCost = await permissions.HasAsync(InventoryPermissions.CostView, cancellationToken);
        var seesPrice = await permissions.HasAsync(InventoryPermissions.PriceView, cancellationToken);
        var scope = await access.ScopeAsync(null, cancellationToken);

        // Who sees one of a transfer's two locations reads where the goods came from or went to, not the id of that place.
        Guid? Seen(Guid? binId, Guid? branchId) => scope.All || (branchId is { } id && scope.Branches.Contains(id)) ? binId : null;

        return [.. records.Select(l =>
        {
            var card = products.GetValueOrDefault(l.ProductId);
            var baseUnit = card is null ? string.Empty : units.GetValueOrDefault(card.BaseUnitId) ?? string.Empty;
            var enteredUnit = l.EnteredUnitId is { } unitId ? units.GetValueOrDefault(unitId) : null;
            var branch = names.Branch(l.BranchId);
            var arrived = names.Branch(l.ToBranchId);
            var party = names.Party(l.PartyId);
            var priced = l.Kind != MovementKind.Reversal;
            var condition = l.ToBinId is not null
                ? l.ToConditionName
                : l.FromConditionName; // the Muhafaza column names "Belirtilmemiş" too; only Kaynak/Hedef leave it out (K3)
            return new MovementLineRow(
                l.MovementId,
                l.LineNo,
                l.CreatedAt,
                (int)l.Kind,
                MovementTexts.KindName(l.Kind),
                l.Reason,
                l.CreatedBy,
                names.User(l.CreatedBy),
                l.PartyId,
                party?.Code,
                party?.Name,
                (int)l.DocumentKind,
                l.DocumentId,
                MovementTexts.DocumentLabel(l.DocumentKind, l.DocumentId, l.DocumentCode),
                MovementTexts.DocumentLink(l.DocumentKind, l.DocumentId),
                l.BranchId,
                branch,
                l.ProductId,
                card?.InternalCode ?? string.Empty,
                card?.Designation ?? string.Empty,
                l.Quantity,
                baseUnit,
                l.EnteredQuantity,
                enteredUnit,
                MovementTexts.Quantity(l.Quantity, baseUnit, l.EnteredQuantity, enteredUnit),
                Seen(l.FromBinId, l.BranchId),
                MovementTexts.Place(l.FromBinCode, l.FromBinKind, branch, l.FromConditionName, l.FromConditionUnspecified == true, l.FromDocumentKind, l.FromDocumentId, l.FromDocumentCode),
                Seen(l.ToBinId, l.ToBranchId ?? l.BranchId),
                MovementTexts.Place(l.ToBinCode, l.ToBinKind, arrived ?? branch, l.ToConditionName, l.ToConditionUnspecified == true, l.ToDocumentKind, l.ToDocumentId, l.ToDocumentCode),
                condition,
                l.ReceiptDate,
                l.LotNo,
                l.ReversesMovementId,
                l.ReversedByMovementId)
            {
                BrandName = card is null ? null : brands.GetValueOrDefault(card.BrandId),
                ToBranchId = l.ToBranchId,
                ToBranchCode = arrived,
                BatchId = l.BatchId,
                PurchasePrice = priced && seesCost && MovementTexts.PriceIsPurchase(l.Kind) ? Price(l.UnitPrice, l.PriceCurrency, l.PriceRate) : null,
                SalePrice = priced && seesPrice && MovementTexts.PriceIsSale(l.Kind) ? Price(l.UnitPrice, l.PriceCurrency, l.PriceRate) : null,
                UnitCost = priced && seesCost ? Price(l.BatchUnitCost, l.BatchCostCurrency, l.BatchCostRate) : null,
            };
        })];
    }

    private static ReportPrice? Price(decimal? amount, string? currency, decimal? rate) =>
        amount is { } value ? new ReportPrice(value, string.IsNullOrEmpty(currency) ? DefaultCurrency : currency, rate) : null;

    /// <summary>The names a page shows, each set asked of its module once.</summary>
    private async Task<PageNames> NamesAsync(IEnumerable<Guid?> userIds, IEnumerable<Guid?> partyIds, CancellationToken cancellationToken) =>
        new(
            await users.FindManyAsync([.. userIds.OfType<Guid>().Distinct()], cancellationToken),
            await parties.FindManyAsync([.. partyIds.OfType<Guid>().Distinct()], cancellationToken),
            await access.CodesAsync(cancellationToken));

    private sealed record PageNames(
        IReadOnlyDictionary<Guid, UserReference> Users,
        IReadOnlyDictionary<Guid, PartyReference> Parties,
        IReadOnlyDictionary<Guid, string> Branches)
    {
        public string? User(Guid? id) => id is { } key ? Users.GetValueOrDefault(key)?.FullName : null;

        public PartyReference? Party(Guid? id) => id is { } key ? Parties.GetValueOrDefault(key) : null;

        public string? Branch(Guid? id) => id is { } key ? Branches.GetValueOrDefault(key) : null;
    }
}
