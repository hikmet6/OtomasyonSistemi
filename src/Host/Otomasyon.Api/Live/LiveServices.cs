using Microsoft.AspNetCore.Http.Connections;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Api.Live;

/// <summary>The live channel's registrations and its hub's route (issue 17).</summary>
internal static class LiveServices
{
    /// <summary>
    /// SignalR with the source-generated signal JSON, the <c>Live</c> settings, the connection registry, and the broadcaster as
    /// the modules' <see cref="ILiveSignals"/> (replacing the infrastructure's null publisher) and as a hosted service.
    /// Keep-alive 15 s, client timeout 30 s (issue 18: the reverse proxy needs no idle timeout of its own).
    /// </summary>
    public static IServiceCollection AddLiveUpdates(this IServiceCollection services, IConfiguration configuration)
    {
        // Checked at startup: a bad value stops the server with a message naming it (review 17 fix round N-3).
        services.AddOptions<LiveOptions>()
            .Bind(configuration.GetSection(LiveOptions.Section))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<LiveOptions>, LiveOptionsValidation>();
        services
            .AddSignalR(options =>
            {
                options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
            })
            .AddJsonProtocol(options => options.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, LiveJsonContext.Default));
        services.AddSingleton<LiveConnections>();
        services.AddSingleton<LiveBroadcaster>();
        services.Replace(ServiceDescriptor.Singleton<ILiveSignals>(provider => provider.GetRequiredService<LiveBroadcaster>()));
        services.AddHostedService(provider => provider.GetRequiredService<LiveBroadcaster>());
        return services;
    }

    /// <summary>
    /// The hub at <c>/api/live</c>, inside the <c>/api</c> group so it shares its login policy (K5). WebSockets and long
    /// polling only: server-sent events stay off, so no proxy buffering can hold a message (K4, issue 18).
    /// </summary>
    public static IEndpointRouteBuilder MapLiveHub(this IEndpointRouteBuilder api)
    {
        api.MapHub<LiveHub>(LiveWire.Path["/api".Length..], options => options.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling);
        return api;
    }
}
