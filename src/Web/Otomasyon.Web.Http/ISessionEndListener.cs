namespace Otomasyon.Web.Http;

/// <summary>
/// Who <see cref="SessionExpiryHandler"/> tells that the API no longer takes the session: the host's authentication state. Called on
/// whatever thread the answer came in on.
/// </summary>
public interface ISessionEndListener
{
    void MarkSignedOut();
}
