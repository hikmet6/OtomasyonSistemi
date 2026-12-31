using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Devices;
using Otomasyon.Web.Ui.Pages.PersonalPermissions;
using Otomasyon.Web.Ui.Pages.Roles;
using Otomasyon.Web.Ui.Pages.Users;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The windows and pages of users, roles and devices send what they opened with their save (<see cref="StaleEditScreenTests"/>).
/// Refused, they keep what was typed and ticked and say why; the pages that keep their own state offer to read it again.
/// </summary>
public sealed class StaleAccessEditScreenTests
{
    private const string Refusal = "Kayıt siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";
    private const string Key = "Test.Card.View";

    private static readonly RoleReference Sales = new(Guid.NewGuid(), "Satış");
    private static readonly RoleReference Store = new(Guid.NewGuid(), "Depo");

    private static readonly UserSummary Ayse =
        new(Guid.NewGuid(), "ayse", "Ayşe Yılmaz", "ayse@ornek.com", "555", true, default, null, null, null, [Sales], WorkNetworkOnly: true);

    [Fact]
    public async Task The_card_of_a_user()
    {
        List<UpdateUserRequest> sent = [];
        await using var screen = Office((name, args) =>
        {
            Assert.Equal(nameof(IIdentityAdminClient.UpdateUserAsync), name);
            sent.Add((UpdateUserRequest)args[1]!);
            return ApiResult<UserSummary>.Failed([Refusal]);
        });
        var root = await OpenAsync<UserFormDialog>(screen, nameof(UserFormDialog.User), Ayse);

        await screen.TypeAsync("Ad soyad", "Ayşe Demir");
        await SaveTwiceAsync(screen, root);
        DialogRefusalTests.AssertBesideTheButtons(Refusal, await screen.HtmlAsync(root));

        var card = new UserCard("Ayşe Yılmaz", "ayse@ornek.com", "555", true);
        Assert.Equal([new("Ayşe Demir", "ayse@ornek.com", "555", true, card), new("Ayşe Demir", "ayse@ornek.com", "555", true, card)], sent);
    }

    [Fact]
    public async Task The_roles_of_a_user()
    {
        List<(Guid[] Roles, Guid[] Opened)> sent = [];
        await using var screen = Office((name, args) =>
        {
            if (name == nameof(IIdentityAdminClient.GetAssignableRolesAsync))
            {
                return List(Sales, Store);
            }

            Assert.Equal(nameof(IIdentityAdminClient.SetUserRolesAsync), name);
            sent.Add(([.. (IReadOnlyList<Guid>)args[1]!], [.. (IReadOnlyList<Guid>)args[2]!]));
            return ApiResult.Failed([Refusal]);
        });
        var root = await OpenAsync<UserRolesDialog>(screen, nameof(UserRolesDialog.User), Ayse);

        await screen.RunAsync(() => screen.Parts<MudCheckBox<bool>>().Single(b => b.Label == "Depo").ValueChanged.InvokeAsync(true));
        await SaveTwiceAsync(screen, root);
        DialogRefusalTests.AssertBesideTheButtons(Refusal, await screen.HtmlAsync(root));

        Assert.Equal(2, sent.Count);
        Assert.All(sent, s => Assert.Equal(new[] { Sales.Id, Store.Id }.Order(), s.Roles.Order()));
        Assert.All(sent, s => Assert.Equal([Sales.Id], s.Opened));
    }

    /// <summary>Access to a location that is not in the list is not sent as wanted, but it was read: the save says so.</summary>
    [Fact]
    public async Task The_location_access_of_a_user()
    {
        var depot = new BranchInfo(Guid.NewGuid(), "DEPO", "Depo", BranchType.Warehouse, [], false);
        UserBranchAccessEntry[] read = [new(depot.Id, BranchAccessLevel.View), new(Guid.NewGuid(), BranchAccessLevel.Operate)];
        List<(UserBranchAccessEntry[] Access, UserBranchAccessEntry[] Opened)> sent = [];
        await using var screen = Office(
            (name, args) =>
            {
                if (name == nameof(IIdentityAdminClient.GetUserBranchAccessAsync))
                {
                    return List(read);
                }

                Assert.Equal(nameof(IIdentityAdminClient.SetUserBranchAccessAsync), name);
                sent.Add(([.. (IReadOnlyList<UserBranchAccessEntry>)args[1]!], [.. (IReadOnlyList<UserBranchAccessEntry>)args[2]!]));
                return ApiResult.Failed([Refusal]);
            },
            depot);
        var root = await OpenAsync<UserBranchAccessDialog>(screen, nameof(UserBranchAccessDialog.User), Ayse);

        await screen.RunAsync(() => screen.Parts<MudSelect<BranchAccessLevel?>>().Single().ValueChanged.InvokeAsync(BranchAccessLevel.Operate));
        await SaveTwiceAsync(screen, root);
        DialogRefusalTests.AssertBesideTheButtons(Refusal, await screen.HtmlAsync(root));

        Assert.Equal(2, sent.Count);
        Assert.All(sent, s => Assert.Equal([new(depot.Id, BranchAccessLevel.Operate)], s.Access));
        Assert.All(sent, s => Assert.Equal(read, s.Opened));
    }

    /// <summary>The list behind the window reads itself again when a colleague saves: the window still says what it opened.</summary>
    [Fact]
    public async Task The_device_window_over_a_list_that_reads_itself_again()
    {
        var person = new UserReference(Guid.NewGuid(), "ayse", "Ayşe Yılmaz");
        var device = new RegisteredDeviceSummary(
            Guid.NewGuid(), "Depo telefonu", Channels.Phone, Guid.NewGuid(), DeviceStatus.Approved, false, [person], person, null, default, null, null);
        var reads = 0;
        List<ApproveDeviceRequest> sent = [];
        var transport = new FakeLiveTransport();
        using var live = new LiveUpdates(transport);
        await live.StartAsync("ayse");
        await using var screen = Office((name, args) =>
        {
            switch (name)
            {
                case nameof(IIdentityAdminClient.GetDevicesAsync):
                    return List(++reads == 1 ? device : device with { Name = "Onun verdiği ad", BranchId = null, AllowAllUsers = true, AllowedUsers = [] });
                case nameof(IIdentityAdminClient.GetDeviceAssignableUsersAsync):
                    return List(person);
                default:
                    Assert.Equal(nameof(IIdentityAdminClient.ApproveDeviceAsync), name);
                    sent.Add((ApproveDeviceRequest)args[1]!);
                    return ApiResult.Failed([Refusal]);
            }
        }, live: live);
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.ShowAsync<DevicesPage>([]);
        var left = PressAsync(screen, "Düzenle");

        transport.Send(LiveSignal.Everything(LiveTopic.Devices));
        for (var waited = 0; reads < 2 && waited < 100; waited++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, reads);
        await screen.TypeAsync("Cihaz adı", "Benim verdiğim ad");
        await SaveTwiceAsync(screen, root);

        Assert.Equal(2, sent.Count);
        Assert.All(sent, s => Assert.Equal("Benim verdiğim ad", s.Name));
        Assert.All(sent, s => Assert.Equivalent(
            new DeviceSettings(DeviceStatus.Approved, "Depo telefonu", Channels.Phone, device.BranchId, false, [person.Id]), s.Opened, strict: true));

        // Left, the window opens anew with what is stored now, also when no live signal came.
        await screen.ClickAsync("Vazgeç");
        await left;
        Assert.Equal(3, reads);
    }

    [Theory]
    [InlineData("Kartı düzenle")]
    [InlineData("Rolleri ata")]
    [InlineData("Lokasyon erişimi")]
    public async Task The_users_page_reads_again_when_a_window_is_left(string button)
    {
        var reads = 0;
        List<UserSummary> opened = [];
        await using var screen = Office(
            (name, _) => name == nameof(IIdentityAdminClient.GetUsersAsync) ? List(Ayse with { FullName = $"Ad {++reads}" }) : throw new NotSupportedException(name),
            dialogs: Fake.Of<IDialogService>((_, args) =>
            {
                opened.Add((UserSummary)args.OfType<DialogParameters>().Single().Get<object>("User")!);
                return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Cancel())));
            }));
        await screen.ShowAsync<UsersPage>([]);

        await PressAsync(screen, button);
        await PressAsync(screen, button);

        Assert.Equal(["Ad 1", "Ad 2"], opened.Select(u => u.FullName));
    }

    /// <summary>Refused, the ticks stay with the reason next to them; "Yeniden oku" asks for them first and then shows and sends what is stored now.</summary>
    [Fact]
    public async Task The_roles_page()
    {
        PermissionGrant[] first = [new(Key, Channels.Phone)];
        PermissionGrant[] theirs = [new(Key, Channels.Phone | Channels.Computer)];
        List<(PermissionGrant[] Grants, PermissionGrant[] Opened)> sent = [];
        var (reads, answer, asked) = (0, (bool?)null, 0);
        await using var screen = Office((name, args) =>
        {
            switch (name)
            {
                case nameof(IIdentityAdminClient.GetRolesAsync):
                    return List(new RoleSummary(Sales.Id, Sales.Name, reads++ == 0 ? first : theirs));
                case nameof(IIdentityAdminClient.GetPermissionCatalogAsync):
                    return List(new PermissionDefinition(Key, "Test", "Kart", "Görüntüle", string.Empty));
                default:
                    Assert.Equal(nameof(IIdentityAdminClient.SetRolePermissionsAsync), name);
                    sent.Add(([.. (IReadOnlyList<PermissionGrant>)args[1]!], [.. (IReadOnlyList<PermissionGrant>)args[2]!]));
                    return sent.Count < 3 ? ApiResult.Failed([Refusal]) : ApiResult.Ok;
            }
        }, dialogs: Asking(() => answer, () => asked++));
        var root = await screen.ShowAsync<RolesPage>([]);

        Task TickAsync(int column, bool on) => screen.RunAsync(() => screen.Parts<MudCheckBox<bool>>()[column].ValueChanged.InvokeAsync(on));
        await TickAsync(0, false);
        await TickAsync(2, true);
        await SaveTwiceAsync(screen, root);
        await screen.ClickAsync("Yeniden oku");

        Assert.Equal((1, 1), (asked, reads));
        Assert.Equal([false, false, true], screen.Parts<MudCheckBox<bool>>().Select(b => b.GetState(x => x.Value)));
        Assert.All(sent, s => Assert.Equal([new(Key, Channels.DesktopApp)], s.Grants));
        Assert.All(sent, s => Assert.Equal(first, s.Opened));

        answer = true;
        await screen.ClickAsync("Yeniden oku");
        Assert.Equal((2, 2), (asked, reads));
        Assert.Equal([true, true, false], screen.Parts<MudCheckBox<bool>>().Select(b => b.GetState(x => x.Value)));
        Assert.DoesNotContain(Refusal, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await TickAsync(2, true);
        Assert.Empty(screen.Buttons("Yeniden oku"));
        await screen.ClickAsync("Kaydet");
        Assert.Equal([new(Key, Channels.All)], sent[^1].Grants);
        Assert.Equal(theirs, sent[^1].Opened);
    }

    [Fact]
    public async Task The_personal_permissions_page()
    {
        var (reads, answer, asked) = (0, (bool?)null, 0);
        List<(UserPermissionGrant[] Grants, UserPermissionGrant[] Opened)> sent = [];
        await using var screen = Office((name, args) =>
        {
            switch (name)
            {
                case nameof(IIdentityAdminClient.GetUsersAsync):
                    return List(Ayse);
                case nameof(IIdentityAdminClient.GetPermissionCatalogAsync):
                    return List(new PermissionDefinition(Key, "Test", "Kart", "Görüntüle", string.Empty));
                case nameof(IIdentityAdminClient.GetEffectivePermissionsAsync):
                    // Given on the phone and the desktop app, refused on the computer; a role says something too. Then a colleague takes all but the phone.
                    var first = reads++ < 3;
                    PermissionSource role = new(PermissionSourceKind.Role, "Satış");
                    return List(new EffectivePermission(Key, false, (Channels)args[1]! switch
                    {
                        Channels.Phone => [role, new(PermissionSourceKind.UserGrant)],
                        Channels.Computer => first ? [role, new(PermissionSourceKind.UserDeny)] : [role],
                        _ => first ? [new(PermissionSourceKind.UserGrant)] : [],
                    }));
                default:
                    Assert.Equal(nameof(IIdentityAdminClient.SetUserPermissionsAsync), name);
                    sent.Add(([.. (IReadOnlyList<UserPermissionGrant>)args[1]!], [.. (IReadOnlyList<UserPermissionGrant>)args[2]!]));
                    return sent.Count < 3 ? ApiResult.Failed([Refusal]) : ApiResult.Ok;
            }
        }, dialogs: Asking(() => answer, () => asked++));
        var root = await screen.ShowAsync<PersonalPermissionsPage>([]);
        await screen.RunAsync(() => screen.Parts<MudSelect<Guid?>>().Single().SelectOption(Ayse.Id));

        Task SetAsync(int column, UserPermissionEffect? effect) =>
            screen.RunAsync(() => screen.Parts<MudSelect<UserPermissionEffect?>>()[column].ValueChanged.InvokeAsync(effect));
        await SetAsync(1, null);
        await SetAsync(2, null);
        await SaveTwiceAsync(screen, root);
        await screen.ClickAsync("Yeniden oku");

        Assert.Equal((1, 3), (asked, reads));
        Assert.All(sent, s => Assert.Equal([new(Key, Channels.Phone, UserPermissionEffect.Grant)], s.Grants));
        Assert.All(sent, s => Assert.Equal(
            [new(Key, Channels.Phone | Channels.DesktopApp, UserPermissionEffect.Grant), new(Key, Channels.Computer, UserPermissionEffect.Deny)], s.Opened.OrderBy(g => g.Effect)));

        answer = true;
        await screen.ClickAsync("Yeniden oku");
        Assert.Equal((2, 6), (asked, reads));
        Assert.DoesNotContain(Refusal, await screen.HtmlAsync(root), StringComparison.Ordinal);

        await SetAsync(0, UserPermissionEffect.Deny);
        Assert.Empty(screen.Buttons("Yeniden oku"));
        await screen.ClickAsync("Kaydet");
        Assert.Equal([new(Key, Channels.Phone, UserPermissionEffect.Deny)], sent[^1].Grants);
        Assert.Equal([new(Key, Channels.Phone, UserPermissionEffect.Grant)], sent[^1].Opened);
    }

    /// <summary>"Kaydet" twice: refused both times, with the reason on the screen.</summary>
    private static async Task SaveTwiceAsync(ComponentRenderer screen, Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root)
    {
        await screen.ClickAsync("Kaydet");
        Assert.Contains(Refusal, await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.ClickAsync("Kaydet");
    }

    private static async Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent> OpenAsync<TDialog>(ComponentRenderer screen, string parameter, object record)
        where TDialog : IComponent
    {
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<TDialog>("Düzenle", new DialogParameters { [parameter] = record }));
        return root;
    }

    private static ComponentRenderer Office(Func<string, object?[], object> answer, BranchInfo? branch = null, IDialogService? dialogs = null, LiveUpdates? live = null) =>
        ComponentRenderer.CreateFor(
            [IdentityPermissions.UsersView, IdentityPermissions.UsersManage, IdentityPermissions.RolesManage, IdentityPermissions.DevicesView, IdentityPermissions.DevicesManage], services =>
            {
                services.AddSingleton<NavigationManager, LockingNavigation>();
                services.AddSingleton(Fake.Of<IIdentityAdminClient>((name, args) => Task.FromResult(answer(name, args))));
                services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success(branch is null ? [] : [branch]))));
                if (dialogs is not null)
                {
                    services.AddSingleton(dialogs);
                }

                if (live is not null)
                {
                    services.AddSingleton(live);
                }
            });

    private static IDialogService Asking(Func<bool?> answer, Action asked) => Fake.Of<IDialogService>((name, _) =>
    {
        Assert.Equal(nameof(IDialogService.ShowMessageBoxAsync), name);
        asked();
        return Task.FromResult<object>(answer()!);
    });

    private static ApiResult<IReadOnlyList<T>> List<T>(params T[] items) => ApiResult<IReadOnlyList<T>>.Success(items);

    private static Task PressAsync(ComponentRenderer screen, string title) => screen.RunAsync(() =>
        screen.Parts<MudIconButton>().First(b => title.Equals(b.UserAttributes.GetValueOrDefault("title"))).OnClick.InvokeAsync(new()));

    /// <summary>The pages with unsaved ticks lock the way out; nobody leaves here.</summary>
    private sealed class LockingNavigation : NavigationManager
    {
        public LockingNavigation() => Initialize("https://localhost/", "https://localhost/");

        protected override void SetNavigationLockState(bool value)
        {
        }
    }
}
