using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Putaway;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Geri al (issue 15, K10): the engine's reversal behind <see cref="InventoryPermissions.MovementsReverse"/>, with a
/// reason of the <see cref="StockReasonScope.Reversal"/> list. The engine checks the rest and answers in its words: the
/// movement is there (404), not a reversal and not reversed yet (400), the user has İşlem access at its location (403),
/// the goods are still where the movement left them and no shelf of it is being counted (409). No key: the reversal's
/// unique index makes a second send "already reversed". A reversal under a reservation repairs the
/// reservation's open or closed state and its pick lists (T2-04), and one of a shelving its putaway list's. A goods receipt movement is refused (400): its receipt undoes it.
/// So is a transfer's step (T2-06, K3), by the engine: the transfer's screen puts it right. Its picking is undone here, which
/// repairs its pick lists.
/// </summary>
internal static class MovementReversalEndpoints
{
    public const string ReasonRequiredMessage = "Geri almak için bir gerekçe seçin.";

    public const string ReceiptMessage = "Mal kabul hareketi belge ekranından geri alınır.";

    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost("/stock/movements/{id:guid}/reverse", ReverseAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.MovementsReverse));

    private static async Task<IResult> ReverseAsync(
        Guid id,
        ReverseMovementRequest request,
        InventoryDbContext db,
        IStockPosting posting,
        CustomerOrderService orders,
        PutawayService putaway,
        PickListService pickLists,
        ICurrentUser user,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        // A goods receipt keeps its discrepancies and state in step with its movements: they are undone from its screen (T2-01, K9).
        if (await db.StockMovements.AsNoTracking().AnyAsync(m => m.Id == id && m.DocumentKind == DocumentKind.GoodsReceipt, cancellationToken))
        {
            return OperationProblem.Invalid("movementId", ReceiptMessage).ToHttp();
        }

        if (request.ReasonId is not { } reasonId)
        {
            return OperationProblem.Invalid("reasonId", ReasonRequiredMessage).ToHttp();
        }

        var reason = await db.StockReasons.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == reasonId && r.IsActive && r.Scope == StockReasonScope.Reversal, cancellationToken);
        if (reason is null)
        {
            return OperationProblem.Invalid("reasonId", StockOperations.ReasonNotFoundMessage).ToHttp();
        }

        if (StockReasonRules.CheckNote(reason.RequiresNote, reason.Name, request.Note) is { } note)
        {
            return OperationProblem.Invalid(note).ToHttp();
        }

        // Never stamp an empty author on the ledger (as issue 14 refuses a null user before it writes).
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        var outcome = await posting.ReverseAsync(id, StockReasonRules.Text(reason.Name, request.Note), new PostingActor(userId), cancellationToken);
        if (outcome.Posted is not { } posted)
        {
            var failure = outcome.Failure!;

            // The engine names the movement's field on "not found"; here the movement is the route, so it is a 404. A
            // refusal on a line is the state of a shelf now (counted, inactive), not a field the user sent: 409 with the
            // engine's words (K10, review 15 M-3).
            return (failure.Code == PostingFailureCode.NotFound && failure.Field == "movementId"
                ? new OperationProblem(StatusCodes.Status404NotFound, failure.Message)
                : failure.Code == PostingFailureCode.Invalid && failure.Field?.StartsWith("lines[", StringComparison.Ordinal) == true
                    ? new OperationProblem(StatusCodes.Status409Conflict, failure.Message)
                    : StockOperations.FromFailure(failure)).ToHttp();
        }

        var document = await db.StockMovements.AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new { m.DocumentKind, m.DocumentId })
            .SingleAsync(cancellationToken);
        if (CustomerOrderService.IsOrder(document.DocumentKind))
        {
            await orders.RepairDocumentAsync(document.DocumentId, cancellationToken);
            await pickLists.RepairAfterReversalAsync(document.DocumentId, id, cancellationToken);

            // The repair may reopen or close the reservation and changes its totals: its screens read it again (issue 17,
            // review 17 engine I-1). The stock part went out with the posting.
            LiveFilters.Publish(http, new LiveSignal(LiveTopic.Reservations, [], [], [], document.DocumentId));
            LiveFilters.Publish(http, new LiveSignal(LiveTopic.Picking, [], [], [], document.DocumentId));

            // An order that is open again waits for what is prepared for it at another location, whose screens said it does not (T2-08).
            foreach (var fetch in await db.Transfers.AsNoTracking()
                .Where(t => t.OrderId == document.DocumentId && t.Status == TransferStatus.Preparing)
                .Select(t => new { t.Id, t.SourceBranchId, t.TargetBranchId })
                .ToListAsync(cancellationToken))
            {
                LiveFilters.Publish(http, new LiveSignal(LiveTopic.Transfers, [], [], [fetch.SourceBranchId, fetch.TargetBranchId], fetch.Id));
                LiveFilters.Publish(http, new LiveSignal(LiveTopic.Picking, [], [], [fetch.SourceBranchId], fetch.Id));
            }
        }
        else if (document.DocumentKind == DocumentKind.Transfer)
        {
            await pickLists.RepairAfterReversalAsync(document.DocumentId, id, cancellationToken);
            var ends = await db.Transfers.AsNoTracking()
                .Where(t => t.Id == document.DocumentId)
                .Select(t => new { t.SourceBranchId, t.TargetBranchId })
                .SingleOrDefaultAsync(cancellationToken);
            if (ends is not null)
            {
                LiveFilters.Publish(http, new LiveSignal(LiveTopic.Transfers, [], [], [ends.SourceBranchId, ends.TargetBranchId], document.DocumentId));
                LiveFilters.Publish(http, new LiveSignal(LiveTopic.Picking, [], [], [ends.SourceBranchId], document.DocumentId));
            }
        }
        else if (document.DocumentKind == DocumentKind.PutawayList)
        {
            await putaway.RepairListAsync(document.DocumentId, cancellationToken);

            // A completed list may be open again, and its receipt is no longer "Raflandı" on the list of receipts (T2-02, K7).
            LiveFilters.Publish(http, new LiveSignal(LiveTopic.Putaway, [], [], [], document.DocumentId));
        }

        return Results.Ok(new ReverseMovementResult(posted.MovementId));
    }
}
