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
internal sealed record ReservationOutcome(ReservationOperationResult? Result, OperationProblem? Problem, bool Created = false)
{
    public static implicit operator ReservationOutcome(OperationProblem problem) => new(null, problem);

    public IResult ToHttp() => Problem is { } problem
        ? problem.ToHttp()
        : Created
            ? Results.Created($"/api/reservations/{Result!.Reservation.Header.Id}", Result)
            : Results.Ok(Result);
}

/// <summary>
/// Ayırma (issue 11, ADR 0009): a thin document over the ledger. Opening one writes its header and then its Reserve
/// movement; the header's id comes from the form's key, so the same form sent again finds the same document and the
/// engine answers with the first posting. A posting that fails leaves no document behind.
/// </summary>
internal sealed partial class ReservationService(
    InventoryDbContext db,
    StockOperations operations,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    ICompanyDirectory company,
    BinAccess access,
    TimeProvider clock)
{
    private const string PrimaryKey = "PK_Reservations";

    /// <summary>
    /// Opens a reservation: (1) its id from the key; (2) the form checked before anything is written; (3) the header with
    /// its code; (4) the Reserve posting into Ayrılanlar under the document; (5) the header removed again when the posting
    /// fails; (6) a second send of the key (or a concurrent one, caught by the primary key) gets the first posting's answer.
    /// </summary>
    public async Task<ReservationOutcome> CreateAsync(CreateReservationRequest request, CancellationToken cancellationToken)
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

        var today = IstanbulDate.Today(clock);
        var expiresAt = request.ExpiresAt ?? ReservationRules.DefaultExpiry(today);
        if (ReservationRules.CheckExpiry(expiresAt, today) is { } past)
        {
            return OperationProblem.Invalid("expiresAt", past);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = ReservationRules.IdFor(companyId, request.IdempotencyKey);
        var document = new DocumentRef(DocumentKind.Reservation, id);
        var form = new StockOperationRequest(
            request.IdempotencyKey,
            request.Lines,
            request.BranchId == Guid.Empty ? null : request.BranchId,
            request.PartyId == Guid.Empty ? null : request.PartyId,
            Note: note);
        var prepared = await operations.PrepareAsync(OperationRules.For(StockOperation.Reserve), form, document, cancellationToken);
        if (prepared.Problem is { } problem)
        {
            return problem;
        }

        var inserted = false;
        if (!await db.Reservations.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken))
        {
            db.Reservations.Add(new Reservation
            {
                Id = id,
                CompanyId = companyId,
                Code = await db.NextReservationCodeAsync(cancellationToken),
                BranchId = prepared.Value!.BranchId,
                PartyId = form.PartyId!.Value,
                ExpiresAt = expiresAt,
                Note = note,
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                inserted = true;
            }
            catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, PrimaryKey))
            {
                // The same form, sent at the same moment, wrote the header first: its posting answers this one too.
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        var outcome = await operations.PostAsync(prepared.Value!, cancellationToken);
        if (outcome.Problem is { } failure)
        {
            if (inserted && !await db.StockMovements.AnyAsync(m => m.DocumentKind == DocumentKind.Reservation && m.DocumentId == id, cancellationToken))
            {
                await db.Reservations.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken);
            }

            return failure;
        }

        return await AnsweredAsync(id, outcome.Result!, created: !outcome.Result!.AlreadyPosted, cancellationToken);
    }

    /// <summary>Adds products to an open reservation: another Reserve movement under the same document.</summary>
    public async Task<ReservationOutcome> AddLinesAsync(Guid id, AddReservationLinesRequest request, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await OpenAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var form = new StockOperationRequest(request.IdempotencyKey, request.Lines, reservation!.BranchId, reservation.PartyId);
        var prepared = await operations.PrepareAsync(
            OperationRules.For(StockOperation.Reserve), form, new DocumentRef(DocumentKind.Reservation, id), cancellationToken);
        if (prepared.Problem is { } invalid)
        {
            return invalid;
        }

        var outcome = await operations.PostAsync(prepared.Value!, cancellationToken);
        return outcome.Problem is { } failure ? failure : await AnsweredAsync(id, outcome.Result!, created: false, cancellationToken);
    }

    /// <summary>
    /// The reservation to change: it exists (404), the caller sees its location (403; the posting checks İşlem), and,
    /// with its state repaired against the balance, it is still open (400).
    /// </summary>
    private async Task<(Reservation? Value, OperationProblem? Problem)> OpenAsync(Guid id, CancellationToken cancellationToken)
    {
        var reservation = await db.Reservations.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reservation is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, "Ayırma bulunamadı."));
        }

        if (!await access.CanViewAsync(reservation.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        reservation = await RepairedAsync(id, cancellationToken);
        return reservation!.ClosedAt is null ? (reservation, null) : (null, OperationProblem.Invalid("reservation", ReservationRules.ClosedMessage));
    }

    private async Task<ReservationOutcome> AnsweredAsync(Guid id, StockOperationResult operation, bool created, CancellationToken cancellationToken)
    {
        var reservation = (await RepairedAsync(id, cancellationToken))!;
        var detail = await ReadDetailAsync(reservation, cancellationToken);
        return new ReservationOutcome(new ReservationOperationResult(detail, operation), null, created);
    }
}
