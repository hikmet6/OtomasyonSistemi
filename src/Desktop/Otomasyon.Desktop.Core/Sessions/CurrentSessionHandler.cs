using System.Net;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// The screens' way to the server: each call goes out in the name of the session that is there at that moment, since a workspace gets a new one while
/// its screens stay open. Without a live session the answer is the server's own "signed out", given here: there is nobody left to ask for, and the
/// end of a session is not to be found out a second time.
/// </summary>
internal sealed class CurrentSessionHandler(Func<DesktopSession> current) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var session = current();
        return session.IsLive
            ? session.SendAsync(request, cancellationToken)
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request });
    }
}
