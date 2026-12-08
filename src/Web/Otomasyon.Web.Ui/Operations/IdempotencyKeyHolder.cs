using System.Text.Json;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// The idempotency key of one form (issue 11). The same form sent again keeps its key, so a retry after a lost answer is
/// written once; a changed form gets a new key (the API refuses another body under a used key with 409), and so does the
/// next form after a success. Pure: the form calls it with its body as it stands.
/// </summary>
public sealed class IdempotencyKeyHolder
{
    private string? fingerprint;
    private string key = NewKey();

    /// <summary>The key for this body: the one before when the body did not change since, a new one when it did.</summary>
    public string KeyFor(string bodyFingerprint)
    {
        if (bodyFingerprint != fingerprint)
        {
            fingerprint = bodyFingerprint;
            key = NewKey();
        }

        return key;
    }

    /// <summary>The key for a request, fingerprinted without its key (<see cref="Fingerprint"/>).</summary>
    public string KeyFor<T>(T requestWithoutKey) => KeyFor(Fingerprint(requestWithoutKey));

    /// <summary>The form was written: whatever is sent next is another operation, even if it looks the same.</summary>
    public void Succeeded()
    {
        fingerprint = null;
        key = NewKey();
    }

    /// <summary>The body as JSON; send it with its key left empty so the key does not change its own fingerprint.</summary>
    public static string Fingerprint<T>(T body) => JsonSerializer.Serialize(body);

    /// <summary>32 hex characters: well inside the API's 64.</summary>
    private static string NewKey() => Guid.NewGuid().ToString("N");
}
