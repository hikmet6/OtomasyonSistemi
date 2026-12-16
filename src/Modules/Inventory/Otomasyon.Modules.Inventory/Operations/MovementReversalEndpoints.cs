using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Geri al (issue 15, K10): the engine's reversal behind <see cref="InventoryPermissions.MovementsReverse"/>, with a
/// reason of the <see cref="StockReasonScope.Reversal"/> list. The engine checks the rest and answers in its words: the
/// movement is there (404), not a reversal and not reversed yet (400), the user has İşlem access at its location (403),
/// the goods are still where the movement left them (409). No key: the reversal's unique index makes a second send
/// "already reversed". A reversal under a reservation repairs the reservation's open or closed state.
/// </summary>
internal static class MovementReversalEndpoints
{
    public const string ReasonRequiredMessage = "Geri almak için bir gerekçe seçin.";

    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost("/stock/movements/{id:guid}/reverse", ReverseAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.MovementsReverse));

    private static async Task<IResult> ReverseAsync(
        Guid id,
        ReverseMovementRequest request,
        InventoryDbContext db,
        IStockPosting posting,
        ReservationService reservations,
        ICurrentUser user,
        CancellationToken cancellationToken)
    {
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

        var outcome = await posting.ReverseAsync(id, StockReasonRules.Text(reason.Name, request.Note), new PostingActor(user.UserId ?? Guid.Empty), cancellationToken);
        if (outcome.Posted is not { } posted)
        {
            var failure = outcome.Failure!;

            // The engine names the movement's field on "not found"; here the movement is the route, so it is a 404.
            return (failure.Code == PostingFailureCode.NotFound && failure.Field == "movementId"
                ? new OperationProblem(StatusCodes.Status404NotFound, failure.Message)
                : StockOperations.FromFailure(failure)).ToHttp();
        }

        var document = await db.StockMovements.AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new { m.DocumentKind, m.DocumentId })
            .SingleAsync(cancellationToken);
        if (document.DocumentKind == DocumentKind.Reservation)
        {
            await reservations.RepairDocumentAsync(document.DocumentId, cancellationToken);
        }

        return Results.Ok(new ReverseMovementResult(posted.MovementId));
    }
}
