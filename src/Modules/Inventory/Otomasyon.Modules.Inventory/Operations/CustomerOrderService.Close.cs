using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Distribution;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

internal sealed partial class CustomerOrderService
{
    public const string NotInReservationMessage = "Bu ürün bu ayırmada yok.";

    public const string NoReturnShelfMessage = "Geri alınacak rafı seçin.";

    public const string NothingHeldMessage = "Bu siparişin Ayrılanlar'da ya da Gidecekler'de malı yok.";

    public const string PutBackChangedMessage = "Sipariş değişti; liste yenilendi, miktara yeniden bakın.";

    public const string NothingToDeliverMessage = "Bu siparişte teslim edilecek mal yok; hazırdaki mal rafa geri alınacak.";

    public const string ShelfOnListMessage = "Dağıtım listesinden teslimde mal raftan verilmez.";

    public const string ShelfOnReservationMessage = "Ayırmada mal raftan verilmez; önce ürün ekleyin ya da belgeyi siparişe dönüştürün.";

    /// <summary>What a form of "all that is left" (no lines) adds to its body under its key, so it differs from one of named lines.</summary>
    private const string WholeRestFingerprint = "lines:rest";

    /// <summary>What <see cref="ReturnOrderRequest.OnlyUnwanted"/> adds.</summary>
    private const string OnlyUnwantedFingerprint = "only:unwanted";

    /// <summary>What <see cref="DeliverOrderRequest.DistributionListId"/> adds before the id; without a list nothing is added.</summary>
    private const string FromListFingerprint = "from:list:";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Teslim et: goods out of what the document holds in Gidecekler and Ayrılanlar to its customer (a Deliver under the
    /// document, the customer on the movement); <see cref="DeliverOrderRequest.Lines"/> null delivers all that is left of what the
    /// customer gets: goods the order does not want any more stay for "Rafa geri al" (T2-09, K4). A line
    /// of an order may name a shelf instead (T2-04, K17); the order then gets no more than it wants, held under its lock. The
    /// reservation closes when nothing is left. An expired reservation is delivered like any other. The sale is written with
    /// the prices of the document (T2-04, K16), whoever delivers; a line without one is delivered without one. A delivery from a
    /// distribution list gives no more than the list has left (T2-09, K8).
    /// </summary>
    public Task<OrderOutcome> DeliverAsync(Guid id, DeliverOrderRequest request, CancellationToken cancellationToken) =>
        AnsweredOnceAsync(request.IdempotencyKey, () => TryDeliverAsync(id, request, cancellationToken), cancellationToken);

    private async Task<OrderOutcome> TryDeliverAsync(Guid id, DeliverOrderRequest request, CancellationToken cancellationToken)
    {
        var (answer, reservation, detail, stored) = await StartAsync(id, request.IdempotencyKey, MovementKind.Deliver, cancellationToken);
        if (answer is not null)
        {
            return answer;
        }

        var replaying = stored is not null;
        var wanted = request.Lines ?? (replaying
            ? [.. Rebuilt(stored!).Select(l => new DeliverLine(l.ProductId, l.Quantity))]
            : [.. detail!.Lines.Where(l => l.Deliverable > 0).Select(l => new DeliverLine(l.ProductId, l.Deliverable))]);
        if (!replaying && reservation!.CancelledAt is not null)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, OrderTake.CancelledMessage);
        }

        if (!replaying && request.Lines is null && wanted.Count == 0 && detail!.Lines.Any(l => l.Remaining > 0))
        {
            return OperationProblem.Invalid("reservation", NothingToDeliverMessage);
        }

        var fromShelf = wanted.Any(l => l?.FromBinId is not null);
        if (fromShelf && reservation!.Type != CustomerOrderType.Order)
        {
            return OperationProblem.Invalid($"lines[{wanted.ToList().FindIndex(l => l?.FromBinId is not null)}].fromBinId", ShelfOnReservationMessage);
        }

        if (fromShelf && request.DistributionListId is not null)
        {
            return OperationProblem.Invalid($"lines[{wanted.ToList().FindIndex(l => l?.FromBinId is not null)}].fromBinId", ShelfOnListMessage);
        }

        if (!replaying && CheckLeft(detail!, [.. wanted.Select(l => new OrderTakeLine(l?.ProductId ?? Guid.Empty, l?.Quantity ?? 0m, l?.FromBinId is not null))]) is { } left)
        {
            return left;
        }

        var prices = replaying ? WrittenPrices(stored!) : await DocumentPricesAsync(id, cancellationToken);
        var form = new StockOperationRequest(
            request.IdempotencyKey,
            [.. wanted.Select(l => l is null ? null! : Priced(
                new OperationLine(l.ProductId, l.Quantity, FromBinId: l.FromBinId, FromBatchId: l.BatchId, FromConditionId: l.ConditionId),
                prices.GetValueOrDefault(l.ProductId)))],
            reservation!.BranchId,
            reservation.PartyId,
            Note: request.Note,
            OverrideAllocation: request.OverrideAllocation)
        {
            ReceivedBy = request.ReceivedBy,
        };
        return await PostAsync(
            reservation, StockOperation.Deliver, form, request.Lines is null, replaying, cancellationToken,
            async (context, ct) =>
                await OrderTake.CheckAsync(context, id, [.. wanted.Select(l => new OrderTakeLine(l.ProductId, l.Quantity, l.FromBinId is not null))], delivers: true, ct)
                ?? (request.DistributionListId is { } list
                    ? await DistributionDelivery.CheckAsync(
                        context, list, id, wanted.Select(l => (l.ProductId, l.Quantity)),
                        product => detail!.Lines.FirstOrDefault(l => l.ProductId == product)?.Designation ?? string.Empty, ct)
                    : null),
            request.DistributionListId is { } from ? $"{FromListFingerprint}{from:D}" : null);
    }

    /// <summary>
    /// The same form may have won between this one's look for its key and its refusal, and closed the document or left nothing
    /// in it (E-4): its key looked up again, the refused one is tried once more and answered from what was written.
    /// </summary>
    private async Task<OrderOutcome> AnsweredOnceAsync(string? key, Func<Task<OrderOutcome>> attempt, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(key) is { } wrongKey)
        {
            return wrongKey;
        }

        var outcome = await attempt();
        return outcome.Problem is not null && await operations.FindKeyedAsync(key, cancellationToken) is not null ? await attempt() : outcome;
    }

    private static OperationLine Priced(OperationLine line, LinePrice? price) =>
        price is null ? line : line with { UnitPrice = price.UnitPrice, Currency = price.Currency, Rate = price.Rate };

    /// <summary>The prices of the document's lines per base unit, the unit a delivery is written in; lines without one are left out.</summary>
    private async Task<Dictionary<Guid, LinePrice>> DocumentPricesAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var lines = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == orderId && l.UnitPrice != null).ToListAsync(cancellationToken);
        var factors = lines.Any(l => l.EnteredUnitId is not null)
            ? await catalog.GetUnitFactorsAsync([.. lines.Select(l => l.ProductId)], cancellationToken)
            : new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>();
        return lines.ToDictionary(
            l => l.ProductId,
            l => new LinePrice(
                SalePriceRules.ToBase(l.UnitPrice!.Value, l.EnteredUnitId is { } unit ? factors.GetValueOrDefault(l.ProductId)?.GetValueOrDefault(unit, 1m) ?? 1m : 1m),
                l.Currency,
                l.Rate));
    }

    /// <summary>
    /// The prices a delivery sent again was written with: its body under its key holds them, whatever the document's price
    /// is by now. A form of before T2-04 that named two prices for one product is not built again; its key then answers 409.
    /// </summary>
    private static Dictionary<Guid, LinePrice> WrittenPrices(IReadOnlyList<StockMovementLine> stored) =>
        stored.GroupBy(l => l.ProductId).Select(g => g.First()).Where(l => l.UnitPrice is not null)
            .ToDictionary(l => l.ProductId, l => new LinePrice(l.UnitPrice!.Value, l.PriceCurrency, l.PriceRate));

    /// <summary>
    /// İptal et ve rafa geri al: goods out of what the document holds in Gidecekler and Ayrılanlar (T2-04, K12) back to a shelf (an Unreserve under the
    /// document; the batch stays, and the condition unless the line names the one the goods came back in, T2-09, K5). Each product goes to the shelf named, or to the suggested one (where it was
    /// last taken from, Gelenler when that shelf is gone or inactive); <see cref="ReturnOrderRequest.Lines"/> null
    /// takes back all that is left, <see cref="ReturnOrderRequest.OnlyUnwanted"/> no more than the order does not want any more.
    /// </summary>
    public Task<OrderOutcome> ReturnAsync(Guid id, ReturnOrderRequest request, CancellationToken cancellationToken) =>
        AnsweredOnceAsync(request.IdempotencyKey, () => TryReturnAsync(id, request, cancellationToken), cancellationToken);

    private async Task<OrderOutcome> TryReturnAsync(Guid id, ReturnOrderRequest request, CancellationToken cancellationToken)
    {
        var (answer, reservation, detail, stored) = await StartAsync(id, request.IdempotencyKey, MovementKind.Unreserve, cancellationToken);
        if (answer is not null)
        {
            return answer;
        }

        var replaying = stored is not null;
        var wanted = request.Lines ?? (replaying
            ? [.. Rebuilt(stored!).Select(l => new ReturnLine(l.ProductId, l.Quantity, l.ToBinId))]
            : [.. detail!.Lines.Where(l => l.Remaining > 0).Select(l => new ReturnLine(l.ProductId, l.Remaining))]);
        if (!replaying && CheckLeft(detail!, [.. wanted.Select(l => new OrderTakeLine(l?.ProductId ?? Guid.Empty, l?.Quantity ?? 0m, false))]) is { } left)
        {
            return left;
        }

        // A form sent again goes back to the shelves it chose the first time, not to today's suggestion.
        var (lines, noShelf) = ReturnLines(wanted, detail!, replaying ? Rebuilt(stored!).ToDictionary(l => l.ProductId, l => l.ToBinId) : []);
        if (noShelf is not null)
        {
            return noShelf;
        }

        var form = new StockOperationRequest(request.IdempotencyKey, lines!, reservation!.BranchId, Note: request.Note);
        return await PostAsync(
            reservation, StockOperation.Unreserve, form, request.Lines is null, replaying, cancellationToken,
            request.OnlyUnwanted ? (context, ct) => OrderPutBack.CheckAsync(context, id, lines!.Select(l => (l.ProductId, l.Quantity)), ct) : null,
            request.OnlyUnwanted ? OnlyUnwantedFingerprint : null);
    }

    /// <summary>The lines of a return with their shelves: the one named, the one chosen before, or the suggested one.</summary>
    private static (List<OperationLine>? Lines, OperationProblem? Problem) ReturnLines(
        IReadOnlyList<ReturnLine> wanted, OrderDetail detail, Dictionary<Guid, Guid?> chosen)
    {
        var suggested = detail.Lines.ToDictionary(l => l.ProductId, l => l.SuggestedReturnBinId);
        var lines = new List<OperationLine>(wanted.Count);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (wanted[i] is null)
            {
                return (null, OperationProblem.Invalid("lines", "Boş satır gönderilemez."));
            }

            var target = wanted[i].ToBinId ?? chosen.GetValueOrDefault(wanted[i].ProductId) ?? suggested.GetValueOrDefault(wanted[i].ProductId);
            if (target is null)
            {
                return (null, OperationProblem.Invalid($"lines[{i}].toBinId", NoReturnShelfMessage));
            }

            lines.Add(new OperationLine(
                wanted[i].ProductId, wanted[i].Quantity, ToBinId: target,
                FromBatchId: wanted[i].FromBatchId, FromConditionId: wanted[i].FromConditionId, ToConditionId: wanted[i].ToConditionId));
        }

        return (lines, null);
    }

    /// <summary>
    /// Süre uzat: moves the last day forward, never back nor to a day gone; a note, when written, replaces the
    /// reservation's note. Needs İşlem at the location like any change to it.
    /// </summary>
    public async Task<(OrderDetail? Value, OperationProblem? Problem)> ExtendAsync(
        Guid id, ExtendOrderRequest request, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await OpenAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (!await access.CanOperateAsync(reservation!.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoChangeMessage));
        }

        if (reservation.ExpiresAt is not { } last)
        {
            return (null, OperationProblem.Invalid("expiresAt", ReservationRules.NoExpiryMessage));
        }

        if (ReservationRules.CheckExtension(last, request.ExpiresAt, IstanbulDate.Today(clock)) is { } wrong)
        {
            return (null, OperationProblem.Invalid("expiresAt", wrong));
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > ReservationRules.NoteLength)
        {
            return (null, OperationProblem.Invalid("note", $"Not en çok {ReservationRules.NoteLength} karakter olabilir."));
        }

        var row = await db.CustomerOrders.SingleAsync(r => r.Id == id, cancellationToken);
        // The version the rules were checked against: anything changed since then refuses the save.
        db.Entry(row).Property(r => r.RowVersion).OriginalValue = reservation.RowVersion;
        row.ExpiresAt = request.ExpiresAt;
        row.Note = note ?? row.Note;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Changed meanwhile, turned into an order for one: what the form showed is gone.
            db.ChangeTracker.Clear();
            return (null, Changed());
        }

        db.ChangeTracker.Clear();
        return (await ReadDetailAsync((await RepairedAsync(id, cancellationToken))!, cancellationToken), null);
    }

    /// <summary>
    /// Every line that takes what the document holds names a product of it and asks no more than is left of it (400, with what
    /// is left), and there is something left at all. A line from a shelf is held against the order when it is written.
    /// </summary>
    private static OperationProblem? CheckLeft(OrderDetail detail, IReadOnlyList<OrderTakeLine> wanted)
    {
        if (wanted.Count > 0 && wanted.All(w => w.FromShelf))
        {
            return null;
        }

        var isOrder = detail.Header.Type == CustomerOrderType.Order;
        if (detail.Lines.All(l => l.Remaining <= 0))
        {
            return OperationProblem.Invalid("reservation", isOrder ? NothingHeldMessage : ReservationRules.NothingLeftMessage);
        }

        if (wanted.Count == 0)
        {
            return OperationProblem.Invalid("lines", "En az bir satır girin.");
        }

        var left = detail.Lines.ToDictionary(l => l.ProductId);
        var asked = new Dictionary<Guid, decimal>();
        for (var i = 0; i < wanted.Count; i++)
        {
            var (productId, quantity, fromShelf) = wanted[i];
            if (fromShelf)
            {
                continue;
            }

            if (!left.TryGetValue(productId, out var line))
            {
                return OperationProblem.Invalid($"lines[{i}].productId", isOrder ? NotInOrderMessage : NotInReservationMessage);
            }

            var remaining = line.Remaining;
            asked[productId] = asked.GetValueOrDefault(productId) + quantity;
            if (asked[productId] > remaining)
            {
                return new OperationProblem(
                    StatusCodes.Status400BadRequest,
                    $"{(isOrder ? OrderTexts.HeldAt(remaining, line.InOutgoing) + " bu üründen" : "Bu ayırmada")} {remaining.ToString("0.###", Turkish)} kaldı, {asked[productId].ToString("0.###", Turkish)} istendi.",
                    $"lines[{i}].quantity",
                    remaining);
            }
        }

        return null;
    }

    private async Task<OrderOutcome> PostAsync(
        CustomerOrder order, StockOperation operation, StockOperationRequest form, bool wholeRest, bool replaying, CancellationToken cancellationToken,
        Func<InventoryDbContext, CancellationToken, Task<PostingFailure?>>? bound = null, string? mark = null)
    {
        var prepared = await operations.PrepareAsync(
            OperationRules.For(operation), form, order.Document, cancellationToken, replaying, documentPrices: true);
        if (prepared.Problem is { } invalid)
        {
            return invalid;
        }

        var posting = prepared.Value! with
        {
            Request = prepared.Value!.Request with
            {
                Fingerprint = StockOperations.Fingerprint(wholeRest ? WholeRestFingerprint : null, mark, prepared.Value!.Request.Fingerprint),
            },
        };
        if (bound is not null)
        {
            // The order is locked and checked first; the slip of a delivery is written only when the goods are the order's to take.
            posting = posting with { Request = posting.Request with { NewDocument = posting.Request.NewDocument?.After(bound) ?? new PostingDocumentHeader(bound) } };
        }

        var outcome = await operations.PostAsync(posting, cancellationToken);
        return outcome.Problem is { } failure ? failure : await AnsweredAsync(order.Id, outcome.Result!, created: false, cancellationToken);
    }

    /// <summary>
    /// The lines a form of "all that is left" asked for, read back from the movement its key wrote: one per product in
    /// the order written, the parts of a picked line added up, with the shelf it went to. Built again, the form gives the
    /// same body, so the engine answers with the first result (review 11, M1); a form of named lines does not, since it
    /// carried no <see cref="WholeRestFingerprint"/>.
    /// </summary>
    private static List<(Guid ProductId, decimal Quantity, Guid? ToBinId)> Rebuilt(IReadOnlyList<StockMovementLine> stored) =>
        [.. stored.GroupBy(l => l.ProductId).Select(g => (g.Key, g.Sum(l => l.Quantity), g.First().ToBinId))];

    /// <summary>
    /// The reservation a delivery or a return works on, with its detail. Open (repaired against the balance) and visible
    /// to the caller; or, when the key already wrote a movement of this kind under this reservation, whatever its state
    /// now, with that movement's lines: the posting then answers the form from it. A key that wrote anything else is a
    /// conflict.
    /// </summary>
    private async Task<(OrderOutcome? Answer, CustomerOrder? Order, OrderDetail? Detail, IReadOnlyList<StockMovementLine>? Stored)> StartAsync(
        Guid id, string? key, MovementKind kind, CancellationToken cancellationToken)
    {
        var keyed = await operations.FindKeyedAsync(key, cancellationToken);
        if (keyed is null)
        {
            var (open, problem) = await OpenAsync(id, cancellationToken);
            return problem is not null ? (problem, null, null, null) : (null, open, await ReadDetailAsync(open!, cancellationToken), null);
        }

        if (!DocumentKinds.IsOrder(keyed.DocumentKind) || keyed.DocumentId != id || keyed.Kind != kind)
        {
            return (new OperationProblem(StatusCodes.Status409Conflict, Stock.StockPosting.KeyReusedMessage, "idempotencyKey"), null, null, null);
        }

        var (reservation, missing) = await OpenAsync(id, cancellationToken, mustBeOpen: false);
        if (missing is not null)
        {
            return (missing, null, null, null);
        }

        if (!await access.CanOperateAsync(reservation!.BranchId, cancellationToken))
        {
            return (new OperationProblem(StatusCodes.Status403Forbidden, Stock.StockPosting.NoAccessMessage), null, null, null);
        }

        var stored = await db.StockMovementLines.AsNoTracking().Where(l => l.MovementId == keyed.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        return (null, reservation, await ReadDetailAsync(reservation, cancellationToken), stored);
    }
}
