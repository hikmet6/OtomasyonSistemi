using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Putaway;

/// <summary>What the putaway lists (T2-02) add to the module: their services and their permissions (Stok › Raflama).</summary>
internal static class PutawayRegistration
{
    public static IServiceCollection AddPutaway(this IServiceCollection services)
    {
        services.AddScoped<PutawayQueries>();
        services.AddScoped<PutawayService>();
        services.AddScoped<IExportSource, PutawayListExportSource>();
        services.AddScoped<IExportSource, PutawayLineExportSource>();

        Define(services, PutawayPermissions.View, "Görüntüle",
            "Raflama listelerini, ayrıntısını ve Raflanacak sayısını erişebildiği lokasyonlarda görür", [.. StartingRoles.NonAdministrators]);
        Define(services, PutawayPermissions.Perform, "Rafla",
            "Gelenler'deki maldan raflama listesi açar, malı rafa yerleştirir, listeyi gerekçeyle kapatır (İşlem erişimi olan lokasyonda)",
            [StartingRoles.BranchManager, StartingRoles.Warehouse]);
        Define(services, PutawayPermissions.Export, "Excel'e aktar",
            "Raflama listelerini (liste ve ayrıntılı liste) Excel dosyası olarak indirir", [StartingRoles.BranchManager]);
        return services;
    }

    private static void Define(IServiceCollection services, string key, string action, string description, string[] roles) =>
        services.AddSingleton(new PermissionDefinition(key, "Stok", "Raflama", action, description, roles));
}
