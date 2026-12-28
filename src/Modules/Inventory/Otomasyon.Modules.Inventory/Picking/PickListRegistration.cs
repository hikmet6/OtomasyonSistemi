using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>What the pick lists (T2-04) add to the module: their service and their permissions (Stok › Toplama).</summary>
internal static class PickListRegistration
{
    public static IServiceCollection AddPicking(this IServiceCollection services)
    {
        services.AddScoped<PickListService>();
        services.AddScoped<IExportSource, PickListExportSource>();
        services.AddScoped<IExportSource, PickListLineExportSource>();
        services.AddScoped<IExportSource, OutgoingExportSource>();

        Define(services, PickListPermissions.View, "Görüntüle",
            "Toplama listelerini ve ayrıntısını erişebildiği lokasyonlarda görür, listeyi yazdırır", [.. StartingRoles.NonAdministrators]);
        Define(services, PickListPermissions.Execute, "Topla",
            "Siparişe tahsisli mal ve transfer için toplama listesi açar, malı raftan Gidecekler'e alır, listeyi gerekçeyle kapatır (İşlem erişimi olan lokasyonda)",
            [StartingRoles.BranchManager, StartingRoles.Warehouse]);
        Define(services, PickListPermissions.Export, "Excel'e aktar",
            "Toplama listelerini (liste ve ayrıntılı liste) ve Gidecekler'i Excel dosyası olarak indirir", [StartingRoles.BranchManager]);
        return services;
    }

    private static void Define(IServiceCollection services, string key, string action, string description, string[] roles) =>
        services.AddSingleton(new PermissionDefinition(key, "Stok", "Toplama", action, description, roles));
}
