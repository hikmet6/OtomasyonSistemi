using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

internal sealed partial class StockPosting
{
    public const string NoAccessMessage = "Bu lokasyonda stok işlemi yetkiniz yok.";

    public const string InactiveTargetMessage = "Pasif rafa mal konamaz.";

    public const string ClosedReservedMessage = "Bu lokasyonda Ayrılanlar alanı kullanılmıyor.";

    public const string PassiveCardMessage = "Pasif karta yeni stok girilemez.";

    public const string SerialMessage = "Seri numaralı takip sonraki sürümde.";

    public const string SupplierRequiredMessage = "Tedarikçiyi seçin.";

    /// <summary>The movement as it will be written, apart from its lines.</summary>
    private sealed record MovementHeader(
        MovementKind Kind, string? Reason, string? Note, Guid? PartyId, DocumentRef Document, string? IdempotencyKey, byte[]? RequestHash,
        Guid? ReversesMovementId, PostingDocumentHeader? NewDocument = null, bool OverrideAllocation = false);

    /// <summary>A price the actor may record, normalized.</summary>
    private sealed record KeptPrice(decimal UnitPrice, string Currency, decimal? Rate);

    /// <summary>A request line with what was read for it: the card, the quantity in base units, the entry's condition and price.</summary>
    private sealed record LineContext(
        int Index, PostingLine Line, ProductInfo Product, decimal Quantity, decimal Factor, Guid? EntryConditionId, KeptPrice? Price);

    /// <summary>Everything read before the transaction: the location, the bins named, the cards, the conditions.</summary>
    private sealed class PostingContext
    {
        public required Guid BranchId { get; init; }

        /// <summary>The location the goods arrive at, when it is another one (T2-06, K3): only a transfer's receipt has it.</summary>
        public Guid? ToBranchId { get; init; }

        /// <summary>The locations the movement touches, the one it happened at first.</summary>
        public IReadOnlyList<Guid> Branches => ToBranchId is { } to ? [BranchId, to] : [BranchId];

        public required Dictionary<Guid, Bin> Bins { get; init; }

        public required IReadOnlyList<StorageConditionInfo> Conditions { get; init; }

        public required List<LineContext> Lines { get; init; }

        public required MovementKind Kind { get; init; }

        /// <summary>The count whose difference this posting writes (its own lock lets it through); null for anything else.</summary>
        public Guid? OwnCount { get; init; }
    }

    private sealed record ContextResult(PostingContext? Context, PostingFailure? Failure)
    {
        public static implicit operator ContextResult(PostingFailure failure) => new(null, failure);

        public static implicit operator ContextResult(PostingContext context) => new(context, null);
    }

    /// <summary>
    /// The checks that read without locking: cards (exist, active for new stock, not serial-tracked), units and their
    /// factors, lots, receipt dates, the bins and their location (one location per posting; a transfer's receipt goes from one
    /// to another one), access (İşlem there, at the receiving one for that receipt), places and documents against the kind,
    /// storage conditions of new stock, the supplier and the party.
    /// </summary>
    private async Task<ContextResult> ReadContextAsync(PostingRequest request, PostingActor actor, CancellationToken cancellationToken)
    {
        var kind = request.Kind;
        var products = await catalog.FindManyAsync([.. request.Lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var binIds = request.Lines.SelectMany(l => new[] { l.From?.BinId, l.To?.BinId }).OfType<Guid>().Distinct().ToList();
        var bins = await db.Bins.AsNoTracking().Where(b => binIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken);
        var conditions = (await db.StorageConditions.AsNoTracking().ToListAsync(cancellationToken)).Select(StorageConditionWriter.ToInfo).ToList();
        var today = Today();
        var ownCount = CountLockPolicy.OwnCount(kind, request.Document);

        // A transfer's receipt is the one kind whose targets lie elsewhere (T2-06, K2).
        var crosses = MovementRules.CrossesBranches(kind);
        Guid? branchId = null;
        Guid? toBranchId = null;
        var lines = new List<LineContext>(request.Lines.Count);
        var factors = new Dictionary<(Guid, Guid), decimal?>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            string Field(string name) => PostingFailure.LineField(i, name);

            if (!products.TryGetValue(line.ProductId, out var product))
            {
                return PostingFailure.NotFound(Field("productId"), "Stok kartı bulunamadı.", i);
            }

            if (product.TrackingType == TrackingType.Serial)
            {
                return PostingFailure.Invalid(Field("productId"), SerialMessage, i);
            }

            var createsStock = MovementRules.CreatesStock(kind, line);

            // A count may find goods of a card made passive meanwhile (10-S5); only its own difference may bring them in.
            if (createsStock && !product.IsActive && ownCount is null)
            {
                return PostingFailure.Invalid(Field("productId"), PassiveCardMessage, i);
            }

            var factor = 1m;
            if (line.UnitId is { } unitId && unitId != product.BaseUnitId)
            {
                if (!factors.TryGetValue((product.Id, unitId), out var found))
                {
                    found = await catalog.GetUnitFactorAsync(product.Id, unitId, cancellationToken);
                    factors[(product.Id, unitId)] = found;
                }

                if (found is null)
                {
                    return PostingFailure.Invalid(Field("unitId"), "Bu ürün bu birimi kullanmıyor.", i);
                }

                factor = found.Value;
            }

            var (quantity, quantityProblem) = StockQuantityRules.ToBase(line.Quantity, factor, product.BaseUnitAllowsFraction);
            if (quantityProblem is not null)
            {
                return PostingFailure.Invalid(Field("quantity"), quantityProblem, i);
            }

            // S3: a purchase is always traced to its supplier; opening balances and count surpluses have none by nature.
            if (kind is MovementKind.Receipt or MovementKind.GoodsReceipt && line.Batch?.SupplierId is null)
            {
                return PostingFailure.Invalid(Field("supplierId"), SupplierRequiredMessage, i);
            }

            if (line.Batch is { } batch)
            {
                if (BatchFingerprint.NormalizeLot(batch.LotNo) is not null && !product.AllowsLotNumber && product.TrackingType != TrackingType.Lot)
                {
                    return PostingFailure.Invalid(Field("lotNo"), "Bu üründe lot numarası girilmez.", i);
                }

                if (batch.ReceiptDate > today)
                {
                    return PostingFailure.Invalid(Field("receiptDate"), "Giriş tarihi ileri bir tarih olamaz.", i);
                }

                if (batch.SupplierId is { } supplierId && await parties.FindAsync(supplierId, cancellationToken) is not { IsSupplier: true, IsActive: true })
                {
                    return PostingFailure.Invalid(Field("supplierId"), "Tedarikçi, tedarikçi olarak işaretli, aktif bir cari olmalı.", i);
                }
            }

            // Where the line happens: its bins must exist, sit at one location, and suit the kind.
            Bin? from = null;
            Bin? to = null;
            if (line.From?.BinId is { } fromId && !bins.TryGetValue(fromId, out from))
            {
                return PostingFailure.NotFound(Field("from"), "Raf bulunamadı.", i);
            }

            if (line.To?.BinId is { } toId && !bins.TryGetValue(toId, out to))
            {
                return PostingFailure.NotFound(Field("to"), "Raf bulunamadı.", i);
            }

            foreach (var place in new[] { line.From?.BranchId, from?.BranchId, crosses ? null : to?.BranchId })
            {
                if (place is not { } placeBranch)
                {
                    continue;
                }

                branchId ??= placeBranch;
                if (branchId != placeBranch)
                {
                    return crosses
                        ? PostingFailure.Invalid(Field("from"), MovementRules.OneRouteMessage, i)
                        : PostingFailure.Invalid(Field(to is not null ? "to" : "from"), MovementRules.CrossBranchMessage, i);
                }
            }

            if (crosses && to is not null)
            {
                toBranchId ??= to.BranchId;
                if (toBranchId != to.BranchId)
                {
                    return PostingFailure.Invalid(Field("to"), MovementRules.OneRouteMessage, i);
                }

                if (toBranchId == branchId)
                {
                    return PostingFailure.Invalid(Field("to"), MovementRules.SameBranchMessage, i);
                }
            }

            // A condition change stays in its bin: a source without a bin is the target bin.
            var sameBin = kind == MovementKind.ConditionChange ? (from ?? to)?.Id == to?.Id : from is not null && to is not null && from.Id == to.Id;
            if (MovementRules.CheckPlaces(kind, from?.Kind, to?.Kind, sameBin, ofCount: ownCount is not null) is { } placeProblem)
            {
                return PostingFailure.Invalid(Field(to is not null && !MovementRules.TargetKinds(kind).Contains(to.Kind) ? "to" : "from"), placeProblem, i);
            }

            if (from is not null && MovementRules.CheckDocument(kind, from.Kind, line.From!.Document) is { } fromDocument)
            {
                return PostingFailure.Invalid(Field("from"), fromDocument, i);
            }

            if (line.From is { BinId: null } && !line.From.Document.IsNone && MovementRules.AutoSourceKinds(kind, line.From.Document).Count == 0)
            {
                return PostingFailure.Invalid(Field("from"), MovementRules.UntiedMessage, i);
            }

            if (to is not null && MovementRules.CheckDocument(kind, to.Kind, line.To!.Document) is { } toDocument)
            {
                return PostingFailure.Invalid(Field("to"), toDocument, i);
            }

            Guid? entryCondition = null;
            if (createsStock)
            {
                var choice = StorageConditionRules.ForEntry(product.TracksStorageCondition, line.To!.ConditionId, conditions);
                if (choice.Problem is { } conditionProblem)
                {
                    return PostingFailure.Invalid(Field("conditionId"), conditionProblem, i);
                }

                entryCondition = choice.Id;
            }

            lines.Add(new LineContext(i, line, product, quantity, factor, entryCondition, KeepPrice(kind, line.Price, actor)));
        }

        if (branchId is not { } branch || await branches.FindAsync(branch, cancellationToken) is not { } branchInfo)
        {
            return PostingFailure.NotFound("lines[0].from", "Lokasyon bulunamadı.", 0);
        }

        // Who takes the goods over works where they arrive; the sender needs to do nothing for it (K3).
        var worksAt = toBranchId ?? branch;
        var level = (await access.ListAsync(actor.UserId, cancellationToken)).FirstOrDefault(e => e.BranchId == worksAt)?.Level;
        if (level != BranchAccessLevel.Operate)
        {
            return new PostingFailure(PostingFailureCode.Forbidden, NoAccessMessage);
        }

        foreach (var line in lines)
        {
            var from = line.Line.From?.BinId is { } f ? bins[f] : null;
            var to = line.Line.To?.BinId is { } t ? bins[t] : null;
            if ((from?.Kind == BinKind.Reserved || to?.Kind == BinKind.Reserved) && !branchInfo.HasReservedArea)
            {
                return PostingFailure.Invalid(PostingFailure.LineField(line.Index, to?.Kind == BinKind.Reserved ? "to" : "from"), ClosedReservedMessage, line.Index);
            }

            if (line.Line.From is { BinId: null } source && !source.Document.IsNone && !branchInfo.HasReservedArea
                && MovementRules.AutoSourceKinds(kind, source.Document).All(k => k == BinKind.Reserved))
            {
                return PostingFailure.Invalid(PostingFailure.LineField(line.Index, "from"), ClosedReservedMessage, line.Index);
            }
        }

        if (await CheckOwnOrderAsync(request, toBranchId, cancellationToken) is { } notItsOrder)
        {
            return notItsOrder;
        }

        if (request.PartyId is { } partyId && await parties.FindAsync(partyId, cancellationToken) is not { IsActive: true })
        {
            return PostingFailure.Invalid("partyId", "Cari bulunamadı ya da pasif.");
        }

        return new PostingContext { BranchId = branch, ToBranchId = toBranchId, Bins = bins, Conditions = conditions, Lines = lines, Kind = kind, OwnCount = ownCount };
    }

    /// <summary>
    /// A transfer's receipt puts goods into Gidecekler only under the order the transfer is bound to, at that order's location
    /// (T2-08, K5); a transfer that is not bound to one, nowhere but in Gelenler. What a transfer is bound to never changes.
    /// </summary>
    private async Task<PostingFailure?> CheckOwnOrderAsync(PostingRequest request, Guid? toBranchId, CancellationToken cancellationToken)
    {
        if (request.Kind != MovementKind.TransferReceipt || request.Lines.All(l => l.To!.Document.IsNone))
        {
            return null;
        }

        var order = await TransferRules.BoundToAsync(db, request.Document.Id, cancellationToken) is { } orderId
            ? await db.CustomerOrders.AsNoTracking().SingleAsync(o => o.Id == orderId, cancellationToken)
            : null;
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var document = request.Lines[i].To!.Document;
            if (!document.IsNone && (order is null || document != order.Document || toBranchId != order.BranchId))
            {
                return PostingFailure.Invalid(PostingFailure.LineField(i, "to"), OwnOrderMessage, i);
            }
        }

        return null;
    }

    /// <summary>The line's price when the actor may record it: a purchase cost needs the cost permission, a sale price the price permission.</summary>
    private static KeptPrice? KeepPrice(MovementKind kind, LinePrice? price, PostingActor actor)
    {
        if (price is null)
        {
            return null;
        }

        var allowed = MovementRules.PriceIsCost(kind) ? actor.MayRecordCost : actor.MayRecordPrice;
        return allowed ? new KeptPrice(price.UnitPrice, BatchFingerprint.NormalizeCurrency(price.Currency), price.Rate) : null;
    }
}
