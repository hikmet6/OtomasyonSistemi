using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Test-only seam for the client address. TestServer has no network connection, so
/// <c>HttpContext.Connection.RemoteIpAddress</c> is null; this filter, registered only by the test
/// host, sets it from the <see cref="Header"/> request header when that is present. Production reads
/// the real connection address and never looks at this header.
/// </summary>
internal sealed class TestRemoteIpStartupFilter : IStartupFilter
{
    public const string Header = "X-Test-Remote-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            if (IPAddress.TryParse(context.Request.Headers[Header].ToString(), out var address))
            {
                context.Connection.RemoteIpAddress = address;
            }

            return nextMiddleware(context);
        });
        next(app);
    };
}
