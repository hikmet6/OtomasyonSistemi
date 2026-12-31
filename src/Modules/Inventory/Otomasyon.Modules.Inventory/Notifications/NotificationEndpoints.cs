using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Notifications;

/// <summary>
/// Bildirimler (T2-13): the list, the number on the bell, and reading. Whoever is signed in may ask; what they get follows from their
/// permissions and locations, so no permission of its own guards them.
/// </summary>
internal static class NotificationEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/notifications", ListAsync);
        api.MapGet("/notifications/summary", SummaryAsync);
        api.MapPost("/notifications/{id:long}/read", ReadAsync);
        api.MapPost("/notifications/read-all", ReadAllAsync);
    }

    private static async Task<IResult> ListAsync(long? before, int? take, NotificationReader notifications, CancellationToken cancellationToken) =>
        before <= 0
            ? ApiProblems.Validation(nameof(before), "Bir bildirimin numarası olmalı.")
            : Results.Ok(await notifications.PageAsync(before, take, cancellationToken));

    private static async Task<IResult> SummaryAsync(NotificationReader notifications, CancellationToken cancellationToken) =>
        Results.Ok(await notifications.SummaryAsync(cancellationToken));

    private static async Task<IResult> ReadAsync(long id, NotificationReader notifications, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var (found, changed) = await notifications.ReadAsync(id, cancellationToken);
        if (!found)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Bildirim bulunamadı.");
        }

        TellOwnDevices(changed, user, http);
        return Results.NoContent();
    }

    private static async Task<IResult> ReadAllAsync(
        ReadAllNotificationsRequest request, NotificationReader notifications, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        if (request.UpTo < 0)
        {
            return ApiProblems.Validation(nameof(request.UpTo), "Bir bildirimin numarası olmalı.");
        }

        TellOwnDevices(await notifications.ReadAllAsync(request.UpTo, cancellationToken), user, http);
        return Results.NoContent();
    }

    /// <summary>What is read here is read on the person's other devices too; nobody else's screen changes.</summary>
    private static void TellOwnDevices(bool changed, ICurrentUser user, HttpContext http)
    {
        if (changed && user.UserId is { } me)
        {
            LiveFilters.Publish(http, new LiveSignal(LiveTopic.Notifications, [], [], []) { OnlyUserId = me });
        }
    }
}
