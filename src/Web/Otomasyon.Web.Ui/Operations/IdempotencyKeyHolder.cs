using System.Text.Json;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// The idempotency key of one form (issue 11). The same form sent again keeps its key, so a retry after a lost answer is
/// written once; a changed form gets a new key, and so does the next form after a success. Another body under a used key is
/// never written: most of the API refuses it with 409, but the product cards, the company cards, their contacts and activities answer
/// the record that key made (200). Pure: the form calls it with its body as it stands.
/// </summary>
public sealed class IdempotencyKeyHolder
{
    private string? fingerprint;
    private string key = NewKey();

    // The body of the key is on its way, or its answer was lost.
    private bool waiting;

    // The keys whose answer was lost: the body of each may be written.
    private readonly HashSet<string> lost = [];

    /// <summary>The key for this body: the one before when the body did not change since, a new one when it did.</summary>
    public string KeyFor(string bodyFingerprint)
    {
        if (bodyFingerprint != fingerprint)
        {
            fingerprint = bodyFingerprint;
            key = NewKey();
        }

        waiting = true;
        return key;
    }

    /// <summary>The key for a request, fingerprinted without its key (<see cref="Fingerprint"/>).</summary>
    public string KeyFor<T>(T requestWithoutKey) => KeyFor(Fingerprint(requestWithoutKey));

    /// <summary>
    /// Whether the form, as it stands now, is the one that was sent and of which nobody knows yet what became: it is on its way, or its
    /// answer was lost. Nothing but the user may change such a form: changed by an answer that came late (a default, the only row of a
    /// shelf, the shelves of a location), it would go again under another key and be written twice. Asked of the body itself at the moment
    /// of the change, so it needs no drawing, and a form the user changed since is free by itself. A page that asks says what the server
    /// answered with <see cref="Answered"/>.
    /// </summary>
    public bool Holds<T>(T requestWithoutKey) => waiting && Fingerprint(requestWithoutKey) == fingerprint;

    /// <summary>
    /// The answer of a body sent was lost, whatever the form says now: it may be written, so nobody may say that it was not. Only an answer
    /// under that same key settles it, or a success, which ends the form.
    /// </summary>
    public bool Unanswered => lost.Count > 0;

    /// <summary>What came back for the body sent: a refusal wrote nothing, so the form is free again; its key stays.</summary>
    public void Answered(ApiResult result)
    {
        waiting = result.NoAnswer;
        if (result.NoAnswer)
        {
            lost.Add(key);
        }
        else
        {
            lost.Remove(key);
        }
    }

    /// <summary>The form was written: whatever is sent next is another operation, even if it looks the same.</summary>
    public void Succeeded()
    {
        waiting = false;
        lost.Clear();
        fingerprint = null;
        key = NewKey();
    }

    /// <summary>The body as JSON; send it with its key left empty so the key does not change its own fingerprint.</summary>
    public static string Fingerprint<T>(T body) => JsonSerializer.Serialize(body);

    /// <summary>32 hex characters: well inside the API's 64.</summary>
    private static string NewKey() => Guid.NewGuid().ToString("N");
}
