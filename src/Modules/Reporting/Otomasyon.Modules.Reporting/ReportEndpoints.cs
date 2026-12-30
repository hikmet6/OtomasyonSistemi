using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Idle;
using Otomasyon.Modules.Reporting.Movements;
using Otomasyon.Modules.Reporting.Packaging;
using Otomasyon.Modules.Reporting.Purchasing;
using Otomasyon.Modules.Reporting.Reservations;
using Otomasyon.Modules.Reporting.Sales;
using Otomasyon.Modules.Reporting.Stock;

namespace Otomasyon.Modules.Reporting;

/// <summary>
/// The report endpoints (issue 15, T2-11). Hareket Geçmişi and the sales reports, which add up the same facts, need
/// <see cref="InventoryPermissions.MovementsView"/>, Stok Durumu, Raf İçeriği, Hareketsiz Stok and Açık / Eski
/// Muhafazalı <see cref="InventoryPermissions.StockView"/>, Süresi Dolan Ayırmalar <see cref="InventoryPermissions.ReservationsView"/>;
/// every answer keeps to the user's locations (K1). Alım Önerisi (T2-12) is of every location and has
/// <see cref="InventoryPermissions.PurchaseSuggestionView"/> to itself. Read only: nothing here writes.
/// </summary>
internal static class ReportEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var movements = PermissionPolicy.For(InventoryPermissions.MovementsView);

        api.MapGet("/reports/movements", (HttpRequest request, MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.ListAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/movements/users", (MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.UsersAsync(cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/movements/{id:guid}", (Guid id, HttpRequest request, MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.DetailAsync(id, ReportQuery.From(request), cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/movement-lines", (HttpRequest request, MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.LinesAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(movements);

        api.MapGet("/reports/sales/by-customer", (HttpRequest request, SaleQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.PairsAsync(ReportQuery.From(request), byProduct: false, cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/sales/by-product", (HttpRequest request, SaleQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.PairsAsync(ReportQuery.From(request), byProduct: true, cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/sales/groups", (HttpRequest request, SaleQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.GroupsAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(movements);

        // The locations a report may show (K1) for the screens' location box: the caller's own, so no permission beyond signing in.
        api.MapGet("/reports/branches", (ReportAccess access, CancellationToken cancellationToken) =>
            AnswerAsync(() => access.VisibleAsync(cancellationToken))).RequireAuthorization();

        var stock = PermissionPolicy.For(InventoryPermissions.StockView);
        api.MapGet("/reports/stock-status", (HttpRequest request, StockStatusQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.StatusAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(stock);
        api.MapGet("/reports/stock-balances", (HttpRequest request, StockStatusQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.BalancesAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(stock);
        api.MapGet("/reports/bin-contents", (HttpRequest request, StockStatusQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.BinContentsAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(stock);
        api.MapGet("/reports/idle-stock", (HttpRequest request, IdleStockQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.ListAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(stock);
        api.MapGet("/reports/open-packaging", (HttpRequest request, OpenPackagingQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.ListAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(stock);

        api.MapGet("/reports/expired-reservations", (HttpRequest request, ExpiredReservationQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.ListAsync(ReportQuery.From(request), cancellationToken)))
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsView));

        // Of every location, whatever the user may see (R8).
        api.MapGet("/reports/purchase-suggestion", (HttpRequest request, PurchaseQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.ListAsync(ReportQuery.From(request), cancellationToken)))
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.PurchaseSuggestionView));
    }

    private static async Task<IResult> AnswerAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return Results.Ok(await read());
        }
        catch (ReportRefusedException refused)
        {
            return refused.ToHttp();
        }
    }
}
