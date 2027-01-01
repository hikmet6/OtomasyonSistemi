using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Notifications;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>What a reservation operation answers: the operation and the reservation after it, or why nothing was written.</summary>
internal sealed record OrderOutcome(OrderOperationResult? Result, OperationProblem? Problem, bool Created = false)
{
    public static implicit operator OrderOutcome(OperationProblem problem) => new(null, problem);

    public IResult ToHttp() => Problem is { } problem
        ? problem.ToHttp()
        : Created
            ? Results.Created($"/api/orders/{Result!.Order.Header.Id}", Result)
            : Results.Ok(Result);
}

/// <summary>
/// The customer order (Müşteri Siparişi, T2-03) in its two types. Sipariş is in the parts <c>.Orders</c>, <c>.Allocate</c> and
/// <c>.Change</c>. Ayırma (issue 11, ADR 0009) is a thin document over the ledger. Opening one posts its Reserve movement, and the engine
/// writes the header in the same transaction; the header's id comes from the form's key, so the same form sent again finds
/// the same document and the engine answers with the first posting. A posting that fails leaves no document behind.
/// What it answers with is read by <see cref="OrderReader"/>.
/// </summary>
internal sealed partial class CustomerOrderService(
    InventoryDbContext db,
    OrderReader reader,
    StockOperations operations,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    ICompanyDirectory company,
    BinAccess access,
    PickListService pickLists,
    ICurrentUser user,
    NotificationWriter notifications,
    ArrivalNotifications arrivals,
    TimeProvider clock,
    ILogger<CustomerOrderService> logger)
{
    public const string NoChangeMessage = "Bu lokasyonda sipariş değiştirme yetkiniz yok.";

    /// <summary>
    /// Opens a reservation: (1) its id from the key; (2) the form and the right to operate at the location checked before
    /// anything is written or a code is taken; (3) the Reserve posting into Ayrılanlar under the document, the engine adding
    /// the header with its code in the same transaction, so a refused, cancelled or failed posting leaves no header; (4) a
    /// second send of the key (or a concurrent one, caught by the primary key) gets the first posting's answer.
    /// </summary>
    /// <param name="request">The form.</param>
    /// <param name="cancellationToken">Stops it before anything is written.</param>
    /// <param name="acceptsCandidate">An order may name a candidate (Aday): only for <see cref="ICustomerOrders"/>, never from a form.</param>
    public async Task<OrderOutcome> CreateAsync(CreateOrderRequest request, CancellationToken cancellationToken, bool acceptsCandidate = false)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        if (!Enum.IsDefined(request.Type))
        {
            return OperationProblem.Invalid("type", "Belge türü Ayırma ya da Sipariş olmalı.");
        }

        if (!Enum.IsDefined(request.Priority))
        {
            return OperationProblem.Invalid("priority", PriorityMessage);
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > ReservationRules.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {ReservationRules.NoteLength} karakter olabilir.");
        }

        if (request.Type == CustomerOrderType.Order)
        {
            return await CreateOrderAsync(request, note, acceptsCandidate, cancellationToken);
        }

        if (request.SourceBranchId is not null)
        {
            return OperationProblem.Invalid("sourceBranchId", FetchForOrdersMessage);
        }

        if (request.DeliveryDate is not null)
        {
            return OperationProblem.Invalid("deliveryDate", DeliveryOnReservationMessage);
        }

        if (await IsEventKeyAsync(request.IdempotencyKey, cancellationToken))
        {
            return KeyReused();
        }

        // A form sent again under its key is answered from what it wrote, whatever changed since (review 11, M2).
        var replaying = await operations.FindKeyedAsync(request.IdempotencyKey, cancellationToken) is not null;
        var today = IstanbulDate.Today(clock);
        var expiresAt = request.ExpiresAt ?? ReservationRules.DefaultExpiry(today);
        // Past the default week only for one who may extend reservations anyway (review 11, M3; a default changeable later).
        var mayExtend = request.ExpiresAt > ReservationRules.DefaultExpiry(today) && await operations.MayAsync(InventoryPermissions.ReservationsExtend);
        if (!replaying && ReservationRules.CheckExpiry(expiresAt, today, mayExtend) is { } wrong)
        {
            return OperationProblem.Invalid("expiresAt", wrong);
        }

        var (formLines, prices, wrongPrice) = await TakePricesAsync(request.Lines, cancellationToken);
        if (wrongPrice is not null)
        {
            return wrongPrice;
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = ReservationRules.IdFor(companyId, request.IdempotencyKey!);
        // Every new document is of the kind CustomerOrder (T2-03, K2); a form that opened one before then is sent again under
        // the kind it was written with, since the kind is part of the form's body under its key.
        var existing = await db.CustomerOrders.AsNoTracking().Where(o => o.Id == id).Select(o => (DocumentKind?)o.DocumentKind).SingleOrDefaultAsync(cancellationToken);
        var document = new DocumentRef(existing ?? DocumentKind.CustomerOrder, id);
        var form = new StockOperationRequest(
            request.IdempotencyKey,
            formLines,
            request.BranchId == Guid.Empty ? null : request.BranchId,
            request.PartyId == Guid.Empty ? null : request.PartyId,
            Note: note,
            OverrideAllocation: request.OverrideAllocation);
        var prepared = await operations.PrepareAsync(OperationRules.For(StockOperation.Reserve), form, document, cancellationToken, replaying);
        if (prepared.Problem is { } problem)
        {
            return problem;
        }

        // Refused before anything is written, so a user who may only look at the location takes no code.
        var branchId = prepared.Value!.BranchId;
        if (!await access.CanOperateAsync(branchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, StockPosting.NoAccessMessage);
        }

        // The header goes into the posting's own transaction (ADR 0009): it stands only with its Reserve movement. The
        // code is drawn once, when nothing can refuse the posting any more; a deadlock retry reuses it.
        string? code = null;
        var header = PostingDocumentHeader.Adding(
            async (context, _, ct) =>
            {
                code ??= await context.NextOrderCodeAsync(ct);
                context.CustomerOrders.Add(new CustomerOrder
                {
                    Id = id,
                    CompanyId = companyId,
                    Code = code,
                    Type = CustomerOrderType.Reservation,
                    DocumentKind = DocumentKind.CustomerOrder,
                    Priority = request.Priority,
                    BranchId = branchId,
                    PartyId = form.PartyId!.Value,
                    ExpiresAt = expiresAt,
                    Note = note,
                });
                context.OrderEvents.Add(OrderHistory.Entry(companyId, id, OrderEventKind.Created, user.UserId, clock.GetUtcNow()));
                await KeepPricesAsync(context, id, prices, mayChangePrice: true, ct);
            },
            OrderModel.PrimaryKey);
        var posting = prepared.Value with
        {
            Request = prepared.Value.Request with { Fingerprint = ReservationFingerprint(request, prices), NewDocument = header },
        };

        var outcome = await operations.PostAsync(posting, cancellationToken);
        return outcome.Problem is { } failure
            ? failure
            : await AnsweredAsync(id, outcome.Result!, created: !outcome.Result!.AlreadyPosted, cancellationToken);
    }

    /// <summary>
    /// What of a reservation's form its movement does not keep: the last day as the form sent it (none: the default week)
    /// and, when they were given, the priority and the prices; a form without them hashes as it always did (K16).
    /// </summary>
    private static string ReservationFingerprint(CreateOrderRequest request, List<AgreedPrice> prices) =>
        "expiresAt:" + (request.ExpiresAt?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "default")
        + (request.Priority == OrderPriority.Normal ? null : "|priority:" + (int)request.Priority)
        + (PriceFingerprint(prices) is { } priced ? "|" + priced : null);

    /// <summary>
    /// Adds products to an open document: to a reservation another Reserve movement under it, with the prices agreed; to an
    /// order more to want (<see cref="AddToOrderAsync"/>).
    /// </summary>
    public async Task<OrderOutcome> AddLinesAsync(Guid id, AddOrderLinesRequest request, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        // Products added before under this key are answered from that movement, even after the reservation closed (M2).
        var keyed = await operations.FindKeyedAsync(request.IdempotencyKey, cancellationToken);
        // A key that wrote anything else (another movement kind, another document) is a conflict, as on deliver and cancel
        // (review 11 fix round, R2).
        if (keyed is not null && (!DocumentKinds.IsOrder(keyed.DocumentKind) || keyed.DocumentId != id || keyed.Kind != MovementKind.Reserve))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, Stock.StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        if (keyed is null && await db.CustomerOrders.AnyAsync(o => o.Id == id && o.Type == CustomerOrderType.Order, cancellationToken))
        {
            return await AddToOrderAsync(id, request, cancellationToken);
        }

        var replaying = keyed is not null;
        var (reservation, problem) = await OpenAsync(id, cancellationToken, mustBeOpen: !replaying);
        if (problem is not null)
        {
            return problem;
        }

        var (formLines, prices, wrongPrice) = await TakePricesAsync(request.Lines, cancellationToken);
        if (wrongPrice is not null)
        {
            return wrongPrice;
        }

        var form = new StockOperationRequest(request.IdempotencyKey, formLines, reservation!.BranchId, reservation.PartyId, OverrideAllocation: request.OverrideAllocation);
        var prepared = await operations.PrepareAsync(
            OperationRules.For(StockOperation.Reserve), form, reservation.Document, cancellationToken, replaying);
        if (prepared.Problem is { } invalid)
        {
            return invalid;
        }

        // The header is locked first: two forms never open the same product's line at once, and a reservation that became an order
        // since it was read takes no goods without a look at what it wants (T2-09, K3).
        var mayChangePrice = prices.Count > 0 && await operations.MayAsync(InventoryPermissions.PriceChange);
        var step = new PostingDocumentHeader(async (context, ct) =>
            await AllocationStore.LockOrderAsync(context, id, ct) is not { Type: CustomerOrderType.Reservation } ? ToFailure(Changed())
            : prices.Count > 0 ? await KeepPricesAsync(context, id, prices, mayChangePrice, ct)
            : null);
        var posting = prepared.Value! with { Request = prepared.Value!.Request with { NewDocument = step } };
        if (prices.Count > 0)
        {
            posting = posting with { Request = posting.Request with { Fingerprint = PriceFingerprint(prices) } };
        }

        var outcome = await operations.PostAsync(posting, cancellationToken);
        return outcome.Problem is { } failure ? failure : await AnsweredAsync(id, outcome.Result!, created: false, cancellationToken);
    }

    /// <summary>
    /// The reservation to change: it exists (404), the caller sees its location (403; the posting checks İşlem), and,
    /// with its state repaired against the balance, it is still open (400) unless <paramref name="mustBeOpen"/> is false.
    /// </summary>
    private async Task<(CustomerOrder? Value, OperationProblem? Problem)> OpenAsync(Guid id, CancellationToken cancellationToken, bool mustBeOpen = true)
    {
        var reservation = await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reservation is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, OrderRules.NotFoundMessage));
        }

        if (!await access.CanViewAsync(reservation.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, OrderReader.NoAccessMessage));
        }

        reservation = await reader.RepairedAsync(id, cancellationToken);
        return reservation!.ClosedAt is null || !mustBeOpen ? (reservation, null) : (null, OperationProblem.Invalid("reservation", reservation.Type == CustomerOrderType.Order ? OrderRules.OrderClosedMessage : ReservationRules.ClosedMessage));
    }

    private async Task<OrderOutcome> AnsweredAsync(
        Guid id, StockOperationResult? operation, bool created, CancellationToken cancellationToken, bool replayed = false)
    {
        var reservation = (await reader.RepairedAsync(id, cancellationToken))!;
        var detail = await reader.ReadDetailAsync(reservation, cancellationToken);
        return new OrderOutcome(new OrderOperationResult(detail, operation) { Replayed = replayed || operation is { AlreadyPosted: true } }, null, created);
    }
}
