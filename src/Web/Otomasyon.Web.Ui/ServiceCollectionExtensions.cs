using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Web.Ui;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers what the shared screens need: MudBlazor and the permission-claim policies.</summary>
    public static IServiceCollection AddOtomasyonUi(this IServiceCollection services)
    {
        services.AddMudServices();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<Inventory.LabelPrintSelection>();
        services.AddScoped<Search.LocationPreference>();
        services.AddScoped<Favorites.FavoritesState>();
        services.AddScoped<Pending.PendingWork>();
        services.AddScoped<Layout.ShellLocation>();
        return services;
    }
}
