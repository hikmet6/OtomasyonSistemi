using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>What was entered on a form that is emptied when another location is chosen, and what the server said of it.</summary>
public sealed record EnteredForm(StockOperationKind Kind, OperationLineModel Line, BinContentRow? Row, Guid? ReasonId, string? Note, ApiResult? Failure);

/// <summary>
/// The keys of such a form, and the form itself while it waits. A form that was sent and whose answer is missing may be written: when another
/// location is chosen it waits under its own, one at most of each, and stands on the page again, under its key, when that one is chosen. Every
/// location has a key holder of its own, so nothing sent from another one takes the key away.
/// </summary>
public sealed class UnansweredForms(OperationSession session)
{
    private readonly Dictionary<Guid, IdempotencyKeyHolder> keys = [];
    private readonly Dictionary<Guid, EnteredForm> waiting = [];

    /// <summary>The key holder of the chosen location.</summary>
    public IdempotencyKeyHolder Keys => KeysOf(Here);

    /// <summary>The answer of something sent was lost, at whichever location: nobody may say that it was not written.</summary>
    public bool Unanswered => keys.Values.Any(k => k.Unanswered);

    /// <summary>A form waits under a location that is not chosen.</summary>
    public bool Waiting => waiting.Count > 0;

    private Guid Here => session.Branch?.BranchId ?? Guid.Empty;

    /// <summary>
    /// Another location was chosen in the place of <paramref name="left"/>. Keeps the form of the page if its answer is missing, and gives back the one
    /// that waits under the location chosen; the page empties itself first. Only at the choice: what is entered afterwards is never replaced.
    /// </summary>
    /// <param name="request">The body of the form as it stands, for whichever location.</param>
    public EnteredForm? Leave(Guid left, StockOperationRequest request, EnteredForm form)
    {
        if (KeysOf(left).Holds(request with { BranchId = left }))
        {
            waiting[left] = form;
        }

        return waiting.Remove(Here, out var back) ? back : null;
    }

    private IdempotencyKeyHolder KeysOf(Guid location) =>
        keys.TryGetValue(location, out var known) ? known : keys[location] = new IdempotencyKeyHolder();
}
