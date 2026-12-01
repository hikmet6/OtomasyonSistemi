using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Test stand-in for registered devices: the request names its channel in a header, for every user.
/// Without the header a request counts as coming from a computer. <see cref="DeviceFlowApiFactory"/>
/// tests the real device cookie.
/// </summary>
internal sealed class HeaderRequestChannel(IHttpContextAccessor accessor) : IRequestChannel
{
    public const string Header = "X-Test-Channel";

    public Task<Channels> ForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(
            Enum.TryParse<Channels>(accessor.HttpContext?.Request.Headers[Header].ToString(), out var channel) && channel != Channels.None
                ? channel
                : Channels.Computer);
}
