using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
        services.TryAddScoped<Preferences.IPreferenceStore, Preferences.BrowserPreferenceStore>();
        services.AddScoped<Inventory.LabelPrintSelection>();
        services.AddScoped<Search.LocationPreference>();
        services.AddScoped<Operations.UnreadNumbers>();
        // One for each page or window that asks for it.
        services.AddTransient<Organization.GeneralRateReader>();
        services.AddScoped<Organization.CompanyBrand>();
        services.AddScoped<Navigation.UnsavedChanges>();
        services.AddScoped<Favorites.FavoritesState>();
        services.AddScoped<Pending.PendingWork>();
        services.AddScoped<Notifications.NotificationFeed>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<Live.ILiveTransport, Live.NullLiveTransport>();
        services.AddScoped<Live.LiveUpdates>();
        services.AddScoped<Pending.PendingLive>();
        services.AddScoped<Layout.ShellLocation>();
        return services;
    }
}
