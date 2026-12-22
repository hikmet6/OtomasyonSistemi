using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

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
/// Ayırma (issue 11, ADR 0009): a thin document over the ledger. Opening one posts its Reserve movement, and the engine
/// writes the header in the same transaction; the header's id comes from the form's key, so the same form sent again finds
/// the same document and the engine answers with the first posting. A posting that fails leaves no document behind.
/// </summary>
internal sealed partial class CustomerOrderService(
    InventoryDbContext db,
    StockOperations operations,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    ICompanyDirectory company,
    BinAccess access,
    TimeProvider clock)
{
    /// <summary>
    /// Opens a reservation: (1) its id from the key; (2) the form and the right to operate at the location checked before
    /// anything is written or a code is taken; (3) the Reserve posting into Ayrılanlar under the document, the engine adding
    /// the header with its code in the same transaction, so a refused, cancelled or failed posting leaves no header; (4) a
    /// second send of the key (or a concurrent one, caught by the primary key) gets the first posting's answer.
    /// </summary>
    public async Task<OrderOutcome> CreateAsync(CreateOrderRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return OperationProblem.Invalid("idempotencyKey", ReservationRules.KeyRequiredMessage);
        }

        if (request.IdempotencyKey.Length > MovementRules.KeyLength)
        {
            return OperationProblem.Invalid("idempotencyKey", $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > ReservationRules.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {ReservationRules.NoteLength} karakter olabilir.");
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

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = ReservationRules.IdFor(companyId, request.IdempotencyKey);
        // Every new document is of the kind CustomerOrder (T2-03, K2); a form that opened one before then is sent again under
        // the kind it was written with, since the kind is part of the form's body under its key.
        var existing = await db.CustomerOrders.AsNoTracking().Where(o => o.Id == id).Select(o => (DocumentKind?)o.DocumentKind).SingleOrDefaultAsync(cancellationToken);
        var document = new DocumentRef(existing ?? DocumentKind.CustomerOrder, id);
        var form = new StockOperationRequest(
            request.IdempotencyKey,
            request.Lines,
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
        // code is drawn once, when the posting is about to write; a deadlock retry reuses it.
        string? code = null;
        var header = PostingDocumentHeader.Adding(
            async (context, ct) =>
            {
                code ??= await context.NextOrderCodeAsync(ct);
                context.CustomerOrders.Add(new CustomerOrder
                {
                    Id = id,
                    CompanyId = companyId,
                    Code = code,
                    Type = CustomerOrderType.Reservation,
                    DocumentKind = DocumentKind.CustomerOrder,
                    BranchId = branchId,
                    PartyId = form.PartyId!.Value,
                    ExpiresAt = expiresAt,
                    Note = note,
                });
            },
            OrderModel.PrimaryKey);
        var posting = prepared.Value with
        {
            Request = prepared.Value.Request with { Fingerprint = ExpiryFingerprint(request.ExpiresAt), NewDocument = header },
        };

        var outcome = await operations.PostAsync(posting, cancellationToken);
        return outcome.Problem is { } failure
            ? failure
            : await AnsweredAsync(id, outcome.Result!, created: !outcome.Result!.AlreadyPosted, cancellationToken);
    }

    /// <summary>The last day as the form sent it (none: the default week) is part of the form's body under its key.</summary>
    private static string ExpiryFingerprint(DateOnly? expiresAt) =>
        "expiresAt:" + (expiresAt?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "default");

    /// <summary>Adds products to an open reservation: another Reserve movement under the same document.</summary>
    public async Task<OrderOutcome> AddLinesAsync(Guid id, AddOrderLinesRequest request, CancellationToken cancellationToken)
    {
        // Products added before under this key are answered from that movement, even after the reservation closed (M2).
        var keyed = await operations.FindKeyedAsync(request.IdempotencyKey, cancellationToken);
        // A key that wrote anything else (another movement kind, another document) is a conflict, as on deliver and cancel
        // (review 11 fix round, R2).
        if (keyed is not null && (!IsOrder(keyed.DocumentKind) || keyed.DocumentId != id || keyed.Kind != MovementKind.Reserve))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, Stock.StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        var replaying = keyed is not null;
        var (reservation, problem) = await OpenAsync(id, cancellationToken, mustBeOpen: !replaying);
        if (problem is not null)
        {
            return problem;
        }

        var form = new StockOperationRequest(request.IdempotencyKey, request.Lines, reservation!.BranchId, reservation.PartyId, OverrideAllocation: request.OverrideAllocation);
        var prepared = await operations.PrepareAsync(
            OperationRules.For(StockOperation.Reserve), form, reservation.Document, cancellationToken, replaying);
        if (prepared.Problem is { } invalid)
        {
            return invalid;
        }

        var outcome = await operations.PostAsync(prepared.Value!, cancellationToken);
        return outcome.Problem is { } failure ? failure : await AnsweredAsync(id, outcome.Result!, created: false, cancellationToken);
    }

    /// <summary>Whether the ledger names a customer order by this kind (K2).</summary>
    internal static bool IsOrder(DocumentKind kind) => kind is DocumentKind.Reservation or DocumentKind.CustomerOrder;

    /// <summary>
    /// The reservation to change: it exists (404), the caller sees its location (403; the posting checks İşlem), and,
    /// with its state repaired against the balance, it is still open (400) unless <paramref name="mustBeOpen"/> is false.
    /// </summary>
    private async Task<(CustomerOrder? Value, OperationProblem? Problem)> OpenAsync(Guid id, CancellationToken cancellationToken, bool mustBeOpen = true)
    {
        var reservation = await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reservation is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, "Ayırma bulunamadı."));
        }

        if (!await access.CanViewAsync(reservation.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        reservation = await RepairedAsync(id, cancellationToken);
        return reservation!.ClosedAt is null || !mustBeOpen ? (reservation, null) : (null, OperationProblem.Invalid("reservation", ReservationRules.ClosedMessage));
    }

    private async Task<OrderOutcome> AnsweredAsync(Guid id, StockOperationResult operation, bool created, CancellationToken cancellationToken)
    {
        var reservation = (await RepairedAsync(id, cancellationToken))!;
        var detail = await ReadDetailAsync(reservation, cancellationToken);
        return new OrderOutcome(new OrderOperationResult(detail, operation), null, created);
    }
}
