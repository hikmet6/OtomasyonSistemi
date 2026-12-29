using Otomasyon.Modules.Inventory.Distribution;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// The document step that writes the slip of a delivery or a counter sale with its movement (T2-04, K13): both stand or
/// neither does. The code is drawn once, after every check that can refuse the posting (B-10), so a refusal uses up none and a
/// deadlock retry keeps it; only a connection lost just then leaves a gap in the series (it is no legal document).
/// </summary>
internal static class DeliveryNoteWriter
{
    public static PostingDocumentHeader Step(
        Guid companyId, Guid branchId, Guid partyId, Guid? orderId, string? receivedBy, Guid? userId, TimeProvider clock)
    {
        string? code = null;
        return PostingDocumentHeader.Adding(async (db, movementId, cancellationToken) =>
        {
            code ??= await db.NextDeliveryNoteCodeAsync(cancellationToken);

            // A clock set back since the order's list was made must not date its delivery before the list, which would not see it.
            var at = clock.GetUtcNow();
            if (orderId is { } listed && await DistributionListReader.OpenSinceAsync(db, listed, cancellationToken) is { } since && since >= at)
            {
                at = since.AddTicks(1);
            }

            db.DeliveryNotes.Add(new DeliveryNote
            {
                Id = Guid.CreateVersion7(),
                CompanyId = companyId,
                Code = code,
                BranchId = branchId,
                PartyId = partyId,
                OrderId = orderId,
                MovementId = movementId,
                ReceivedBy = DeliveryNoteRules.ReceivedBy(receivedBy),
                CreatedAt = at,
                CreatedBy = userId,
            });

            // The last lock of the posting (T2-09): the list the order is on closes with the delivery that settles it.
            if (orderId is { } order)
            {
                await db.SaveChangesAsync(cancellationToken);
                await DistributionListCloser.CloseSettledAsync(db, order, userId, clock, cancellationToken);
            }
        });
    }
}
