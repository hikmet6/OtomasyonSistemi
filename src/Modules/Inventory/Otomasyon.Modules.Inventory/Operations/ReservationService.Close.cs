using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

internal sealed partial class ReservationService
{
    public const string NotInReservationMessage = "Bu ürün bu ayırmada yok.";

    public const string NoReturnShelfMessage = "Geri alınacak rafı seçin.";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Teslim et: goods out of the reservation's Ayrılanlar balance to its customer (a Deliver under the document, the
    /// customer on the movement); <see cref="DeliverReservationRequest.Lines"/> null delivers all that is left. The
    /// reservation closes when nothing is left. An expired reservation is delivered like any other.
    /// </summary>
    public async Task<ReservationOutcome> DeliverAsync(Guid id, DeliverReservationRequest request, CancellationToken cancellationToken)
    {
        var (answer, reservation, detail, replaying) = await StartAsync(id, request.IdempotencyKey, request.Lines is null, cancellationToken);
        if (answer is not null)
        {
            return answer;
        }

        var wanted = request.Lines ?? [.. detail!.Lines.Where(l => l.Remaining > 0).Select(l => new DeliverLine(l.ProductId, l.Remaining))];
        if (!replaying && CheckLeft(detail!, wanted.Select(l => (l?.ProductId ?? Guid.Empty, l?.Quantity ?? 0m)).ToList()) is { } left)
        {
            return left;
        }

        var form = new StockOperationRequest(
            request.IdempotencyKey,
            [.. wanted.Select(l => l is null ? null! : new OperationLine(l.ProductId, l.Quantity, UnitPrice: l.UnitPrice, Currency: l.Currency, Rate: l.Rate))],
            reservation!.BranchId,
            reservation.PartyId,
            Note: request.Note);
        return await PostAsync(id, StockOperation.Deliver, form, cancellationToken);
    }

    /// <summary>
    /// İptal et ve rafa geri al: goods out of the reservation's Ayrılanlar balance back to a shelf (an Unreserve under the
    /// document; batch and condition stay). Each product goes to the shelf named, or to the suggested one (where it was
    /// last taken from, Gelenler when that shelf is gone or inactive); <see cref="CancelReservationRequest.Lines"/> null
    /// takes back all that is left.
    /// </summary>
    public async Task<ReservationOutcome> CancelAsync(Guid id, CancelReservationRequest request, CancellationToken cancellationToken)
    {
        var (answer, reservation, detail, replaying) = await StartAsync(id, request.IdempotencyKey, request.Lines is null, cancellationToken);
        if (answer is not null)
        {
            return answer;
        }

        var wanted = request.Lines ?? [.. detail!.Lines.Where(l => l.Remaining > 0).Select(l => new ReturnLine(l.ProductId, l.Remaining))];
        if (!replaying && CheckLeft(detail!, wanted.Select(l => (l?.ProductId ?? Guid.Empty, l?.Quantity ?? 0m)).ToList()) is { } left)
        {
            return left;
        }

        var suggested = detail!.Lines.ToDictionary(l => l.ProductId, l => l.SuggestedReturnBinId);
        var lines = new List<OperationLine>(wanted.Count);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (wanted[i] is null)
            {
                return OperationProblem.Invalid("lines", "Boş satır gönderilemez.");
            }

            var target = wanted[i].ToBinId ?? suggested.GetValueOrDefault(wanted[i].ProductId);
            if (target is null)
            {
                return OperationProblem.Invalid($"lines[{i}].toBinId", NoReturnShelfMessage);
            }

            lines.Add(new OperationLine(wanted[i].ProductId, wanted[i].Quantity, ToBinId: target));
        }

        var form = new StockOperationRequest(request.IdempotencyKey, lines, reservation!.BranchId, Note: request.Note);
        return await PostAsync(id, StockOperation.Unreserve, form, cancellationToken);
    }

    /// <summary>
    /// Süre uzat: moves the last day forward, never back nor to a day gone; a note, when written, replaces the
    /// reservation's note. Needs İşlem at the location like any change to it.
    /// </summary>
    public async Task<(ReservationDetail? Value, OperationProblem? Problem)> ExtendAsync(
        Guid id, ExtendReservationRequest request, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await OpenAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (!await access.CanOperateAsync(reservation!.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, "Bu lokasyonda ayırma değiştirme yetkiniz yok."));
        }

        if (ReservationRules.CheckExtension(reservation.ExpiresAt, request.ExpiresAt, IstanbulDate.Today(clock)) is { } wrong)
        {
            return (null, OperationProblem.Invalid("expiresAt", wrong));
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > ReservationRules.NoteLength)
        {
            return (null, OperationProblem.Invalid("note", $"Not en çok {ReservationRules.NoteLength} karakter olabilir."));
        }

        var row = await db.Reservations.SingleAsync(r => r.Id == id, cancellationToken);
        row.ExpiresAt = request.ExpiresAt;
        row.Note = note ?? row.Note;
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return (await ReadDetailAsync((await RepairedAsync(id, cancellationToken))!, cancellationToken), null);
    }

    /// <summary>
    /// Every line names a product of the reservation and asks no more than is left of it (400, with what is left); the
    /// reservation has something left at all.
    /// </summary>
    private static OperationProblem? CheckLeft(ReservationDetail detail, IReadOnlyList<(Guid ProductId, decimal Quantity)> wanted)
    {
        if (detail.Lines.All(l => l.Remaining <= 0))
        {
            return OperationProblem.Invalid("reservation", ReservationRules.NothingLeftMessage);
        }

        if (wanted.Count == 0)
        {
            return OperationProblem.Invalid("lines", "En az bir satır girin.");
        }

        var left = detail.Lines.ToDictionary(l => l.ProductId, l => l.Remaining);
        var asked = new Dictionary<Guid, decimal>();
        for (var i = 0; i < wanted.Count; i++)
        {
            var (productId, quantity) = wanted[i];
            if (!left.TryGetValue(productId, out var remaining))
            {
                return OperationProblem.Invalid($"lines[{i}].productId", NotInReservationMessage);
            }

            asked[productId] = asked.GetValueOrDefault(productId) + quantity;
            if (asked[productId] > remaining)
            {
                return new OperationProblem(
                    StatusCodes.Status400BadRequest,
                    $"Bu ayırmada {remaining.ToString("0.###", Turkish)} kaldı, {asked[productId].ToString("0.###", Turkish)} istendi.",
                    $"lines[{i}].quantity",
                    remaining);
            }
        }

        return null;
    }

    private async Task<ReservationOutcome> PostAsync(Guid id, StockOperation operation, StockOperationRequest form, CancellationToken cancellationToken)
    {
        var prepared = await operations.PrepareAsync(
            OperationRules.For(operation), form, new DocumentRef(DocumentKind.Reservation, id), cancellationToken);
        if (prepared.Problem is { } invalid)
        {
            return invalid;
        }

        var outcome = await operations.PostAsync(prepared.Value!, cancellationToken);
        return outcome.Problem is { } failure ? failure : await AnsweredAsync(id, outcome.Result!, created: false, cancellationToken);
    }

    /// <summary>
    /// The answer to a form sent again after it was written. A form that named its lines goes to the posting, which
    /// answers with the first result or a conflict (another body). A form of "all that is left" cannot be built again
    /// (nothing is left now), so the movement its key wrote is the answer; a key used for another document is a conflict.
    /// Null when the key wrote nothing yet.
    /// </summary>
    private async Task<(ReservationOutcome? Answer, bool Replaying)> ReplayAsync(Guid id, string? key, bool wholeRest, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return (null, false);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var movement = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.IdempotencyKey == key)
            .Select(m => new { m.Id, m.DocumentKind, m.DocumentId, m.Kind })
            .SingleOrDefaultAsync(cancellationToken);
        if (movement is null)
        {
            return (null, false);
        }

        if (movement.DocumentKind != DocumentKind.Reservation || movement.DocumentId != id)
        {
            return (new OperationProblem(StatusCodes.Status409Conflict, Stock.StockPosting.KeyReusedMessage, "idempotencyKey"), false);
        }

        var reservation = await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == id, cancellationToken);
        if (!await access.CanOperateAsync(reservation.BranchId, cancellationToken))
        {
            return (new OperationProblem(StatusCodes.Status403Forbidden, Stock.StockPosting.NoAccessMessage), false);
        }

        if (!wholeRest)
        {
            return (null, true);
        }

        var lines = await db.StockMovementLines.AsNoTracking().Where(l => l.MovementId == movement.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        var result = new StockOperationResult(movement.Id, AlreadyPosted: true, [.. lines.Select(l =>
            new OperationResultLine(l.LineNo, l.ProductId, l.Quantity, l.FromBinId, l.ToBinId, l.BatchId, l.FromConditionId, l.ToConditionId))]);
        return (await AnsweredAsync(id, result, created: false, cancellationToken), true);
    }

    /// <summary>
    /// The reservation a delivery or a return works on, with its detail: open (repaired against the balance) and visible
    /// to the caller; or, when the form was sent before, whatever its state now, since the posting answers it.
    /// </summary>
    private async Task<(ReservationOutcome? Answer, Persistence.Reservation? Reservation, ReservationDetail? Detail, bool Replaying)> StartAsync(
        Guid id, string? key, bool wholeRest, CancellationToken cancellationToken)
    {
        var (answer, replaying) = await ReplayAsync(id, key, wholeRest, cancellationToken);
        if (answer is not null)
        {
            return (answer, null, null, replaying);
        }

        Persistence.Reservation? reservation;
        if (replaying)
        {
            reservation = await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == id, cancellationToken);
        }
        else
        {
            var (open, problem) = await OpenAsync(id, cancellationToken);
            if (problem is not null)
            {
                return (problem, null, null, false);
            }

            reservation = open;
        }

        return (null, reservation, await ReadDetailAsync(reservation!, cancellationToken), replaying);
    }
}
