using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Teslim Fişleri (T2-04, K13): the list and one slip, read only; a slip is written by the delivery or the sale itself. "Kur gir"
/// writes to the sale prices behind it, not to the slip, and tells the open screens as a corrected price does.
/// </summary>
internal static class DeliveryNoteEndpoints
{
    public static IServiceCollection AddDeliveryNotes(this IServiceCollection services)
    {
        services.AddScoped<DeliveryNoteService>();
        services.AddScoped<IExportSource, DeliveryNoteExportSource>();
        Define(services, DeliveryNotePermissions.View, "Görüntüle",
            "Teslim fişlerini erişebildiği lokasyonlarda görür ve yazdırır", [.. StartingRoles.NonAdministrators]);
        Define(services, DeliveryNotePermissions.Export, "Excel'e aktar",
            "Teslim fişlerini Excel dosyası olarak indirir", [StartingRoles.BranchManager]);
        return services;
    }

    public static void Map(IEndpointRouteBuilder api)
    {
        var notes = api.MapGroup("/delivery-notes").RequireAuthorization(PermissionPolicy.For(DeliveryNotePermissions.View));
        notes.MapGet("/", async (
            Guid? branchId, Guid? partyId, Guid? orderId, string? source, string? q, DateOnly? from, DateOnly? to, bool? missingRate, int? skip, int? take,
            DeliveryNoteService service, CancellationToken cancellationToken) =>
        {
            var (list, problem) = await service.ListAsync(
                new DeliveryNoteFilter(branchId, partyId, orderId, source, q, from, to, missingRate ?? false), skip, take, cancellationToken);
            return problem?.ToHttp() ?? Results.Ok(list);
        });
        notes.MapGet("/{id:guid}", async (Guid id, DeliveryNoteService service, CancellationToken cancellationToken) =>
        {
            var (detail, problem) = await service.DetailAsync(id, cancellationToken);
            return problem?.ToHttp() ?? Results.Ok(detail);
        });
        notes.MapPost("/{id:guid}/rates", WriteRatesAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.PriceView));
    }

    private static async Task<IResult> WriteRatesAsync(
        Guid id, SetSlipRatesRequest request, SalePriceService prices, DeliveryNoteService notes, HttpContext http, CancellationToken cancellationToken)
    {
        var (written, problem) = await prices.WriteRatesAsync(id, request, cancellationToken);
        if (problem is not null)
        {
            return problem.ToHttp();
        }

        if (written!.ProductIds.Length > 0)
        {
            LiveFilters.Publish(http, new LiveSignal(LiveTopic.Stock, written.ProductIds, [], [written.BranchId]));
        }

        var (detail, unread) = await notes.DetailAsync(id, cancellationToken);
        return unread?.ToHttp() ?? Results.Ok(detail);
    }

    private static void Define(IServiceCollection services, string key, string action, string description, string[] roles) =>
        services.AddSingleton(new PermissionDefinition(key, "Stok", "Teslim Fişi", action, description, roles));
}
