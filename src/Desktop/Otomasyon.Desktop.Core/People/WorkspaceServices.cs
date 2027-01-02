using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Desktop.Core.Live;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pending;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Desktop.Core.People;

/// <summary>
/// The services of one workspace, in two providers (ADR 0036): one set for the workspace itself, and the provider of its tabs, which has that set as
/// existing instances and everything else anew for each page. Another workspace has other providers, so nothing of one person can be reached from a
/// screen of another.
/// </summary>
internal sealed class WorkspaceServices : IAsyncDisposable
{
    private static readonly ServiceProviderOptions Checked = new() { ValidateScopes = true, ValidateOnBuild = true };

    private readonly ServiceProvider own;
    private readonly AsyncServiceScope scope;
    private readonly ServiceProvider tabs;

    /// <param name="openTabs">In the services of the tabs, so that a page can open a file beside itself.</param>
    public WorkspaceServices(
        DesktopHost host, WorkspacePerson person, IAuthClient auth, IPreferenceStore preferences, WorkspaceLive line, WorkspaceTabs openTabs, Func<HttpClient> createHttpClient)
    {
        var services = new ServiceCollection();
        AddShared(services);
        services.AddSingleton<ILiveTransport>(line).AddScoped<LiveUpdates>();
        foreach (var type in OnePerWorkspace)
        {
            services.AddScoped(type);
        }

        own = services.BuildServiceProvider(Checked);
        scope = own.CreateAsyncScope();

        services = [];
        AddShared(services);
        services.AddSingleton(host.Logs).AddLogging().AddSingleton(openTabs);
        services.AddSingleton<AuthenticationStateProvider>(person).AddSingleton(auth).AddAuthorizationCore().AddCascadingAuthenticationState();
        services.AddScoped(_ => new TabLiveTransport(line, host.Clock)).AddScoped<ILiveTransport>(tab => tab.GetRequiredService<TabLiveTransport>());
        services.AddOtomasyonUi();
        foreach (var type in OnePerWorkspace)
        {
            services.Replace(ServiceDescriptor.Singleton(type, scope.ServiceProvider.GetRequiredService(type)));
        }

        host.AddTabServices(services);
        tabs = services.BuildServiceProvider(Checked);

        void AddShared(IServiceCollection to) =>
            to.AddSingleton(host.Clock).AddSingleton(preferences).AddOtomasyonApiClients(_ => createHttpClient());
    }

    /// <summary>
    /// Each of them asks the server and has to show the same in every tab, so there is one for the workspace. The screens get the same ones as in the
    /// browser; what is not in here is a tab's own.
    /// </summary>
    public static IReadOnlyList<Type> OnePerWorkspace { get; } =
    [
        typeof(PendingWork), typeof(PendingLive), typeof(NotificationFeed), typeof(ShellLocation), typeof(LocationPreference), typeof(FavoritesState),
        typeof(CompanyBrand), typeof(CompanyLogo),
    ];

    /// <summary>What the web views make a scope of for every page.</summary>
    public IServiceProvider Tabs => tabs;

    public T Get<T>()
        where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    public async ValueTask DisposeAsync()
    {
        await tabs.DisposeAsync();
        await scope.DisposeAsync();
        await own.DisposeAsync();
    }
}
