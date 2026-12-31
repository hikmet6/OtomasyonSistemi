using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// "Tahsisi aşarak devam et" of one form (T2-03): the flag goes only with the very form whose refusal named the orders the
/// user confirmed. A form changed since is sent plainly and refused with its own orders. Once confirmed the flag stays while
/// the form does not change, so a resend after a lost answer has the same body, keeps its idempotency key and is not
/// written twice. Pure: every call takes the request without the flag and the key.
/// </summary>
public sealed class AllocationOverride
{
    private string? refused;
    private string? confirmed;

    /// <summary>Whether this request carries the flag; <paramref name="pressed"/> when the user has just confirmed it.</summary>
    public bool For<T>(T request, bool pressed)
    {
        var body = IdempotencyKeyHolder.Fingerprint(request);
        if (pressed && body == refused)
        {
            confirmed = body;
        }
        else if (body != confirmed)
        {
            confirmed = null;
        }

        return confirmed is not null;
    }

    /// <summary>Whether this request, sent again without a new confirmation, would carry the flag; changes nothing.</summary>
    public bool Carries<T>(T request) => confirmed is not null && confirmed == IdempotencyKeyHolder.Fingerprint(request);

    /// <summary>What the API answered this request; only a refusal that named orders can be gone past; without the permission (403) the flag is dropped.</summary>
    public void Refused<T>(T request, ApiResult result)
    {
        refused = result.Orders.Count > 0 ? IdempotencyKeyHolder.Fingerprint(request) : null;
        confirmed = result.Forbidden ? null : confirmed;
    }

    /// <summary>The form was written; the next one is asked again.</summary>
    public void Succeeded() => (refused, confirmed) = (null, null);
}
