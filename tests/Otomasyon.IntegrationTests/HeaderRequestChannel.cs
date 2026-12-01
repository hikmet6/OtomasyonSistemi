using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Test stand-in for registered devices (issue 03): the request names its channel in a header.
/// Without the header a request counts as coming from a computer, like the production default.
/// </summary>
internal sealed class HeaderRequestChannel(IHttpContextAccessor accessor) : IRequestChannel
{
    public const string Header = "X-Test-Channel";

    public Channels Current =>
        Enum.TryParse<Channels>(accessor.HttpContext?.Request.Headers[Header].ToString(), out var channel) && channel != Channels.None
            ? channel
            : Channels.Computer;
}
