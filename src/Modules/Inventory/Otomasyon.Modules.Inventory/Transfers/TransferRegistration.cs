using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>What the transfers (T2-06) add to the module: their service and their permissions (Stok › Transfer, K16).</summary>
internal static class TransferRegistration
{
    public static IServiceCollection AddTransfers(this IServiceCollection services)
    {
        services.AddScoped<TransferService>();
        services.AddScoped<IExportSource, TransferExportSource>();
        services.AddScoped<IExportSource, TransferLineExportSource>();

        Define(services, TransferPermissions.View, "Görüntüle",
            "Erişebildiği lokasyondan çıkan ya da oraya gelen transferleri ve ayrıntılarını görür", [.. StartingRoles.NonAdministrators]);
        Define(services, TransferPermissions.Create, "Aç / gönder",
            "Transfer açar, iptal eder, toplanan malı rafa geri alır ve aracı yola çıkarır (gönderen lokasyonda İşlem erişimiyle)",
            [StartingRoles.BranchManager, StartingRoles.Warehouse]);
        Define(services, TransferPermissions.Receive, "Teslim al",
            "Gelen transferin malını teslim alır, fazla gelen malı bildirir (teslim alan lokasyonda İşlem erişimiyle)",
            [StartingRoles.BranchManager, StartingRoles.Warehouse, StartingRoles.Sales]);
        Define(services, TransferPermissions.Resolve, "Farkı karara bağla",
            "Yolda eksik kalan malı \"gönderende kalmış\" ya da \"kayıp\" diye yazar; fazla gelen malı sevke ekler ya da reddeder (gönderen lokasyonda İşlem erişimiyle)",
            [StartingRoles.BranchManager]);
        Define(services, TransferPermissions.Export, "Excel'e aktar",
            "Transferleri ve transfer satırlarını Excel dosyası olarak indirir", [StartingRoles.BranchManager]);
        return services;
    }

    private static void Define(IServiceCollection services, string key, string action, string description, string[] roles) =>
        services.AddSingleton(new PermissionDefinition(key, "Stok", "Transfer", action, description, roles));
}
