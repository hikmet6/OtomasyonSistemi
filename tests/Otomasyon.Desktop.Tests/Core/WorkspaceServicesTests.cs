using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Pending;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class WorkspaceServicesTests : IDisposable
{
    private readonly Desk desk = new();

    /// <summary>Everything a component of the shared screens asks for, so that a new screen cannot forget the desktop app.</summary>
    private static IReadOnlyList<Type> Injected { get; } =
    [
        .. typeof(MainLayout).Assembly.GetTypes()
            .Where(type => type.IsAssignableTo(typeof(IComponent)))
            .SelectMany(type => type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(property => property.IsDefined(typeof(InjectAttribute)))
            .Select(property => property.PropertyType)
            .Distinct()
            .OrderBy(type => type.FullName, StringComparer.Ordinal),
    ];

    public void Dispose() => desk.Dispose();

    [Fact]
    public Task A_tab_has_every_service_the_shared_screens_ask_for() => desk.RunAsync(async () =>
    {
        var workspace = await desk.SignInAsync("ayse");
        await using var tab = workspace.TabServices.CreateAsyncScope();

        Assert.True(Injected.Count > 40, $"{Injected.Count} services found");
        Assert.All(Injected, type => Assert.NotNull(tab.ServiceProvider.GetRequiredService(type)));
        // And the window has to bring these, and no more than these.
        Assert.Empty(FakeWindow.Services.Except(Injected));
    });

    [Fact]
    public Task What_belongs_to_the_workspace_is_the_same_in_all_its_tabs_and_another_in_another_workspace() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var mehmet = await desk.SignInAsync("mehmet");
        await using var first = ayse.TabServices.CreateAsyncScope();
        await using var second = ayse.TabServices.CreateAsyncScope();
        await using var others = mehmet.TabServices.CreateAsyncScope();

        Assert.Equal(8, WorkspaceServices.OnePerWorkspace.Count);
        Assert.All([.. WorkspaceServices.OnePerWorkspace, typeof(AuthenticationStateProvider), typeof(IPreferenceStore), typeof(IAuthClient)], type =>
        {
            Assert.Same(first.ServiceProvider.GetRequiredService(type), second.ServiceProvider.GetRequiredService(type));
            Assert.NotSame(first.ServiceProvider.GetRequiredService(type), others.ServiceProvider.GetRequiredService(type));
        });
        Assert.Same(ayse.Pending, first.ServiceProvider.GetRequiredService<PendingWork>());
        Assert.Same(ayse.Notifications, first.ServiceProvider.GetRequiredService<NotificationFeed>());
        Assert.Same(ayse.Shell, first.ServiceProvider.GetRequiredService<ShellLocation>());
    });

    [Fact]
    public Task Everything_else_of_a_screen_is_its_tabs_own() => desk.RunAsync(async () =>
    {
        var workspace = await desk.SignInAsync("ayse");
        await using var first = workspace.TabServices.CreateAsyncScope();
        await using var second = workspace.TabServices.CreateAsyncScope();

        Assert.All(
            [
                typeof(LiveUpdates), typeof(ILiveTransport), typeof(UnsavedChanges), typeof(UnreadNumbers), typeof(LabelPrintSelection), typeof(HttpClient),
                typeof(IDialogService), typeof(ISnackbar),
            ],
            type => Assert.NotSame(first.ServiceProvider.GetRequiredService(type), second.ServiceProvider.GetRequiredService(type)));
        Assert.NotSame(workspace.Live, first.ServiceProvider.GetRequiredService<LiveUpdates>());
        // And nobody can hold one for all tabs: past a page's scope there is none.
        Assert.Throws<InvalidOperationException>(() => workspace.TabServices.GetRequiredService<LiveUpdates>());
    });

    [Fact]
    public Task A_location_chosen_in_one_tab_is_the_one_of_the_workspace_and_is_remembered_for_the_person() => desk.RunAsync(async () =>
    {
        desk.Server.People["ayse"] = FakeServer.Person("ayse", InventoryPermissions.StockView);
        var workspace = await desk.SignInAsync("ayse");
        await using var first = workspace.TabServices.CreateAsyncScope();
        await using var second = workspace.TabServices.CreateAsyncScope();
        // The location of the computer's own record, until somebody chooses.
        Assert.Equal(FakeServer.Branch, workspace.Shell.Current);

        await first.ServiceProvider.GetRequiredService<LocationPreference>().RememberAsync(null);

        Assert.Null(second.ServiceProvider.GetRequiredService<ShellLocation>().Current);
        Assert.Equal("none", desk.Core.Settings.Recall("ayse", LocationPreference.StorageKey));
        Assert.Null(desk.Core.Settings.Recall("mehmet", LocationPreference.StorageKey));
    });

    [Fact]
    public Task A_screen_can_sign_its_person_out_but_nobody_in() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        await using var ofAyse = ayse.TabServices.CreateAsyncScope();
        var mehmet = await desk.SignInAsync("mehmet");
        await using var ofMehmet = mehmet.TabServices.CreateAsyncScope();

        Assert.Equal(LoginOutcome.Failed, await ofMehmet.ServiceProvider.GetRequiredService<IAuthClient>().LoginAsync("ayse", Desk.Password));
        // A page of somebody whose workspace is locked signs nobody out, least of all whoever is at work.
        await ofAyse.ServiceProvider.GetRequiredService<IAuthClient>().LogoutAsync();
        Assert.Equal([ayse, mehmet], desk.Workspaces.All);

        await ofMehmet.ServiceProvider.GetRequiredService<IAuthClient>().LogoutAsync();
        Assert.Equal([ayse], desk.Workspaces.All);
        Assert.Equal([FakeServer.TokenOf(1)], desk.Server.Sessions);
    });

    [Fact]
    public Task A_page_stays_as_it_is_when_its_person_signs_in_again_and_goes_when_it_is_not_theirs_any_more() => desk.RunAsync(async () =>
    {
        var id = Guid.NewGuid();
        desk.Server.People["ayse"] = FakeServer.Person("ayse", "deneme.gor") with { Id = id };
        var workspace = await desk.SignInAsync("ayse");
        await using var tab = workspace.TabServices.CreateAsyncScope();
        await using var renderer = new HtmlRenderer(tab.ServiceProvider, desk.Logs);
        var drawn = await DrawAsync(renderer, typeof(TypedOnPage));
        var page = Assert.Single(TypedOnPage.Built);
        await renderer.Dispatcher.InvokeAsync(() => page.Type("yarım sipariş"));
        Assert.Equal("yarım sipariş, deneme.gor", await HtmlAsync());

        desk.Server.End(1);
        await desk.AskAsync(FakePage.Load(workspace.Tabs.Home, workspace.TabServices));
        Assert.Equal(LockReason.SessionEnded, workspace.Locked);
        Assert.Equal("yarım sipariş, deneme.gor", await HtmlAsync());

        desk.Server.People["ayse"] = FakeServer.Person("ayse", "deneme.gor", "deneme.yaz") with { Id = id };
        await desk.SignInAsync("ayse");
        Assert.Equal("yarım sipariş, deneme.gor deneme.yaz", await HtmlAsync());
        Assert.Single(TypedOnPage.Built);

        desk.Server.People["ayse"] = FakeServer.Person("ayse") with { Id = id };
        await desk.SignInAsync("ayse");
        Assert.Equal("yetkisiz", await HtmlAsync());

        Task<string> HtmlAsync() => WorkspaceServicesTests.HtmlAsync(renderer, drawn);
    });

    /// <summary>Many of the shared screens look at the permissions once, as they are built, and stay as they are when the person comes back with others.</summary>
    [Fact]
    public Task A_real_screen_that_was_built_for_other_permissions_is_marked_until_it_is_built_anew() => desk.RunAsync(async () =>
    {
        var before = FakeServer.Person("ayse", InventoryPermissions.StockView);
        desk.Server.People["ayse"] = before;
        var workspace = await desk.SignInAsync("ayse");
        var tab = workspace.Tabs.OpenNew("/stok-durumu")!;
        await using var built = new HtmlRenderer(FakePage.Load(tab, workspace.TabServices).Services, desk.Logs);
        var screen = await DrawAsync(built, typeof(StockStatusPage));
        Assert.DoesNotContain("Marka", await HtmlAsync(built, screen), StringComparison.Ordinal);
        Assert.False(tab.HasOldPermissions);

        desk.Server.People["ayse"] = before with { Permissions = [InventoryPermissions.StockView, CatalogPermissions.ProductsView] };
        await desk.SignInAsync("ayse");
        Assert.DoesNotContain("Marka", await HtmlAsync(built, screen), StringComparison.Ordinal);
        Assert.True(tab.HasOldPermissions);

        await using var anew = new HtmlRenderer(FakePage.Load(tab, workspace.TabServices).Services, desk.Logs);
        Assert.Contains("Marka", await HtmlAsync(anew, await DrawAsync(anew, typeof(StockStatusPage))), StringComparison.Ordinal);
        Assert.False(tab.HasOldPermissions);
    });

    [Fact]
    public Task Everything_of_a_workspace_is_disposed_with_it_also_by_a_page_that_goes_later() => desk.RunAsync(async () =>
    {
        var workspace = await desk.SignInAsync("ayse");
        var page = FakePage.Load(workspace.Tabs.Home, workspace.TabServices);
        var http = page.Services.GetRequiredService<HttpClient>();

        await desk.Workspaces.SignOutAsync();

        Assert.Throws<ObjectDisposedException>(() => workspace.TabServices.CreateScope().ServiceProvider.GetService<PendingWork>());
        // What the window has of the workspace itself is no more use to anybody.
        await Assert.ThrowsAsync<ObjectDisposedException>(workspace.Brand.RefreshAsync);
        // The web view lets its page go in its own time.
        await page.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => http.GetAsync("api/deneme", TestContext.Current.CancellationToken));
        Assert.True(desk.Lines[^1].Stopped);
    });

    /// <summary>The page as the router shows it.</summary>
    private static Task<HtmlRootComponent> DrawAsync(HtmlRenderer renderer, Type page) => renderer.Dispatcher.InvokeAsync(() =>
        renderer.RenderComponentAsync<AuthorizeRouteView>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(AuthorizeRouteView.RouteData)] = new RouteData(page, new Dictionary<string, object?>()),
            [nameof(AuthorizeRouteView.NotAuthorized)] = (RenderFragment<AuthenticationState>)(_ => builder => builder.AddContent(0, "yetkisiz")),
        })));

    private static Task<string> HtmlAsync(HtmlRenderer renderer, HtmlRootComponent drawn) =>
        renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(drawn.ToHtmlString()));

    /// <summary>A page that holds what somebody typed, and that only some may see.</summary>
    [Authorize(Policy = PermissionPolicy.Prefix + "deneme.gor")]
    private sealed class TypedOnPage : ComponentBase
    {
        private string typed = "";

        public TypedOnPage() => Built.Add(this);

        public static List<TypedOnPage> Built { get; } = [];

        [CascadingParameter]
        private Task<AuthenticationState> AuthState { get; set; } = default!;

        private string Permissions { get; set; } = "";

        public void Type(string text)
        {
            typed = text;
            StateHasChanged();
        }

        protected override async Task OnParametersSetAsync() =>
            Permissions = string.Join(' ', (await AuthState).User.FindAll(UserClaims.Permission).Select(claim => claim.Value));

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, $"{typed}, {Permissions}");
    }
}
