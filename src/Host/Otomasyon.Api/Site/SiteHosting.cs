using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Otomasyon.Infrastructure.Persistence;

namespace Otomasyon.Api.Site;

/// <summary>
/// The application on the internet (T1-18): behind a reverse proxy on the same computer that ends https and speaks plain http to
/// it. Outside Development the settings are required and https is insisted on; Development runs without any of it.
/// </summary>
internal static class SiteHosting
{
    private const string HealthPath = "/api/health";

    /// <summary>Another name makes every cookie in use unreadable: everybody is signed out and every registered device is unknown.</summary>
    private const string KeysApplicationName = "Otomasyon";

    public static void AddSite(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsDevelopment())
        {
            return;
        }

        var site = SiteSettings.Read(builder.Configuration);

        // The key ring of the session and device cookies: outside the release's folder, so it outlives a new version.
        builder.Services.AddDataProtection().SetApplicationName(KeysApplicationName).PersistKeysToFileSystem(site.Keys);

        // A year, for this address alone: nothing is said about other addresses of the company's domain.
        builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));

        // The port cannot be read from the server's own addresses, as it only listens on plain http.
        builder.Services.AddHttpsRedirection(options => options.HttpsPort = site.Origin.Port);

        // The live hub's WebSocket (ADR 0014): a page of another site may not open one. SameSite=Strict keeps the cookies from it already.
        builder.Services.Configure<WebSocketOptions>(options => options.AllowedOrigins.Add(site.OriginText));
    }

    /// <summary>The first steps of every request; before anything that asks for the visitor's address or for https.</summary>
    public static void UseSite(this WebApplication app)
    {
        // The proxy on this computer names the visitor and that https was used. One step only and only from here, so an address a
        // visitor writes into the header does not count: the proxy's own word is the last one in it.
        var forwarded = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1,
        };
        forwarded.KnownProxies.Clear();
        forwarded.KnownIPNetworks.Clear();
        forwarded.KnownProxies.Add(IPAddress.Loopback);
        forwarded.KnownProxies.Add(IPAddress.IPv6Loopback);
        app.UseForwardedHeaders(forwarded);

        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            // Only who may frame the pages. A policy for scripts is left out until it is tried on a real iPhone (camera, wasm).
            headers.ContentSecurityPolicy = "frame-ancestors 'none'";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "same-origin";
            return next(context);
        });

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        // The check on the server itself asks over plain http.
        app.UseWhen(context => !context.Request.Path.Equals(HealthPath, StringComparison.OrdinalIgnoreCase), branch => branch.UseHttpsRedirection());
    }

    /// <summary>After the migrations, which make the database when there is none.</summary>
    public static async Task CheckDatabaseAsync(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            await DatabaseSettings.RequireRowVersionsAsync(app.Configuration.GetConnectionString("Otomasyon")!, app.Lifetime.ApplicationStopping);
        }
    }
}
