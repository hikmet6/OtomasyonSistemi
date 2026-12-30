using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Layout;
using MudBlazor.Extensions;
using Otomasyon.Web.Ui.Pages.PersonalPermissions;
using Otomasyon.Web.Ui.Pages.Roles;
using Otomasyon.Web.Ui.Pages.Users;

namespace Otomasyon.IntegrationTests;

/// <summary>The screens of users, roles and personal permissions, drawn: what they ask before something is lost or somebody is shut out.</summary>
public sealed class AdministrationScreenTests
{
    private const string Key = "Test.Card.View";

    private static readonly RoleSummary Sales = new(Guid.NewGuid(), "Satış", []);
    private static readonly RoleSummary Store = new(Guid.NewGuid(), "Depo", []);
    private static readonly UserSummary Ayse = User("ayse", "Ayşe Yılmaz", true);
    private static readonly UserSummary Mehmet = User("mehmet", "Mehmet Demir", false);

    private static UserSummary User(string name, string fullName, bool active) => new(Guid.NewGuid(), name, fullName, null, null, active, default, null, null, null, []);

    /// <summary>Whoever stays keeps the ticks, and the list stands at the role they belong to.</summary>
    [Fact]
    public async Task Another_role_is_shown_only_when_the_unsaved_ticks_may_go()
    {
        await using var office = new Office();
        await office.Screen.ShowAsync<RolesPage>([]);

        // Nothing is ticked yet: nothing is asked.
        await office.ChooseRoleAsync(Store);
        await office.ChooseRoleAsync(Sales);
        Assert.Empty(office.Questions);

        await office.TickAsync();
        office.Answer = null;
        await office.ChooseRoleAsync(Store);

        Assert.Contains("Satış", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal((Sales.Id, true), (office.RoleShown, office.Ticked));
        Assert.False(office.Screen.Button("Kaydet").Disabled);

        office.Answer = true;
        await office.ChooseRoleAsync(Store);

        Assert.Equal((2, Store.Id, false), (office.Questions.Count, office.RoleShown, office.Ticked));
        Assert.True(office.Screen.Button("Kaydet").Disabled);
    }

    /// <summary>A new role is shown when it is made, so the ticks of the one before would go as well.</summary>
    [Fact]
    public async Task A_new_role_asks_for_the_unsaved_ticks_too()
    {
        await using var office = new Office();
        await office.Screen.ShowAsync<RolesPage>([]);
        await office.TickAsync();

        await office.Screen.ClickAsync("Yeni rol");
        Assert.Equal((1, 0, true), (office.Questions.Count, office.Windows, office.Ticked));

        office.Answer = true;
        await office.Screen.ClickAsync("Yeni rol");
        Assert.Equal((2, 1), (office.Questions.Count, office.Windows));
    }

    [Fact]
    public async Task Another_user_is_shown_only_when_the_unsaved_permissions_may_go()
    {
        await using var office = new Office();
        await office.Screen.ShowAsync<PersonalPermissionsPage>([]);
        await office.ChooseUserAsync(Ayse);
        await office.ChooseUserAsync(Mehmet);
        await office.ChooseUserAsync(Ayse);
        Assert.Empty(office.Questions);

        await office.GrantAsync();
        await office.ChooseUserAsync(Mehmet);

        Assert.Contains("Ayşe Yılmaz", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal((Ayse.Id, UserPermissionEffect.Grant), (office.UserShown, office.Effect));
        Assert.False(office.Screen.Button("Kaydet").Disabled);

        office.Answer = true;
        await office.ChooseUserAsync(Mehmet);

        Assert.Equal((2, Mehmet.Id, null), (office.Questions.Count, office.UserShown, office.Effect));
    }

    /// <summary>What was dropped with a yes is gone, also when the next user could not be read: it is not asked for again.</summary>
    [Fact]
    public async Task A_user_who_could_not_be_read_leaves_nothing_to_ask_for()
    {
        await using var office = new Office { Answer = true };
        await office.Screen.ShowAsync<PersonalPermissionsPage>([]);
        await office.ChooseUserAsync(Ayse);
        await office.GrantAsync();

        office.Fails = true;
        await office.ChooseUserAsync(Mehmet);
        office.Fails = false;
        await office.ChooseUserAsync(Ayse);

        Assert.Single(office.Questions);
        Assert.Null(office.Effect);
    }

    /// <summary>Leaving the page drops the unsaved permissions too: only with a yes. A session that ended goes to the sign-in page unasked.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_page_is_left_only_when_the_unsaved_permissions_may_go(bool roles)
    {
        await using var office = new Office();
        if (roles)
        {
            await office.Screen.ShowAsync<RolesPage>([]);
        }
        else
        {
            await office.Screen.ShowAsync<PersonalPermissionsPage>([]);
            await office.ChooseUserAsync(Ayse);
        }

        // Nothing is ticked yet: nothing is asked.
        Assert.Equal("cihazlar", await office.GoAsync("cihazlar"));

        await (roles ? office.TickAsync() : office.GrantAsync());
        Assert.Equal("cihazlar", await office.GoAsync("urun-ara"));
        Assert.Contains(roles ? "Satış" : "Ayşe Yılmaz", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal((roles, roles ? null : UserPermissionEffect.Grant), (roles && office.Ticked, roles ? null : office.Effect));
        Assert.Equal("giris?returnUrl=roller", await office.GoAsync("giris?returnUrl=roller"));
        Assert.Single(office.Questions);

        office.Answer = true;
        Assert.Equal("urun-ara", await office.GoAsync("urun-ara"));
        Assert.Equal(2, office.Questions.Count);
    }

    /// <summary>The save is on its way and the page is read anew after it: what would be ticked meanwhile would go without a word, so nothing can be.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Nothing_is_ticked_or_chosen_while_a_save_is_on_its_way(bool roles, bool saved)
    {
        await using var office = new Office();
        if (roles)
        {
            await office.Screen.ShowAsync<RolesPage>([]);
            await office.TickAsync();
        }
        else
        {
            await office.Screen.ShowAsync<PersonalPermissionsPage>([]);
            await office.ChooseUserAsync(Ayse);
            await office.GrantAsync();
        }

        Assert.All(office.Doors(roles), open => Assert.True(open));

        var press = office.Screen.ClickAsync("Kaydet");
        Assert.All(office.Doors(roles), open => Assert.False(open));

        office.Fails = !saved;
        office.Save.SetResult(saved ? ApiResult.Ok : ApiResult.Failed(["Bağlantı yok."]));
        await press;

        // Kaydet itself waits for the next tick once the save went well.
        Assert.All(office.Doors(roles), open => Assert.True(open));
        Assert.Equal(saved, office.Screen.Button("Kaydet").Disabled);
    }

    /// <summary>The menu's link of the page itself leaves everything as it is: there is nothing to ask.</summary>
    [Fact]
    public async Task The_link_of_the_page_itself_asks_nothing()
    {
        await using var office = new Office();
        await office.Screen.ShowAsync<RolesPage>([]);
        Assert.Equal("roller", await office.GoAsync("roller"));
        await office.TickAsync();

        Assert.Equal("roller?x=1", await office.GoAsync("roller?x=1"));

        Assert.Empty(office.Questions);
        Assert.True(office.Ticked);
    }

    /// <summary>Signing out drops the unsaved ticks as well: only with a yes. Without any, and once the page is left, nothing is asked.</summary>
    [Fact]
    public async Task Signing_out_asks_for_the_unsaved_ticks()
    {
        await using var office = new Office();
        await office.Screen.ShowAsync<SignOutItem>([]);
        await office.Screen.ShowAsync<RolesPage>([]);
        await office.TickAsync();

        await office.SignOutAsync();
        Assert.Equal((1, 0, true), (office.Questions.Count, office.SignOuts, office.Ticked));

        office.Answer = true;
        await office.SignOutAsync();
        Assert.Equal((2, 1, "giris"), (office.Questions.Count, office.SignOuts, office.Page));

        await office.Screen.LeaveAsync<RolesPage>();
        await office.SignOutAsync();
        Assert.Equal((2, 2), (office.Questions.Count, office.SignOuts));
    }

    [Fact]
    public async Task A_user_is_shut_out_only_after_a_yes_that_names_them_and_let_in_at_once()
    {
        await using var office = new Office();
        await office.Screen.ShowAsync<UsersPage>([]);

        await office.PressAsync("Pasife al");
        Assert.Contains("Ayşe Yılmaz", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Empty(office.Statuses);

        office.Answer = true;
        await office.PressAsync("Pasife al");
        Assert.Equal((Ayse.Id, false), Assert.Single(office.Statuses));

        await office.PressAsync("Aktif yap");
        Assert.Equal((2, (Mehmet.Id, true)), (office.Questions.Count, office.Statuses[^1]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task There_is_no_user_only_when_the_list_was_read(bool fails)
    {
        await using var office = new Office { Fails = fails, Users = [] };
        var html = await office.Screen.HtmlAsync(await office.Screen.ShowAsync<UsersPage>([]));

        Assert.Equal((fails, !fails), (html.Contains("Bağlantı yok.", StringComparison.Ordinal), html.Contains("Kullanıcı yok.", StringComparison.Ordinal)));
    }

    private sealed class Office : IAsyncDisposable
    {
        public Office() => Screen = ComponentRenderer.CreateFor([IdentityPermissions.UsersView, IdentityPermissions.UsersManage, IdentityPermissions.RolesManage], services =>
        {
            services.AddSingleton<NavigationManager>(address);
            services.AddSingleton<IAuthClient>(session);
            services.AddSingleton(Fake.Of<IIdentityAdminClient>(async (name, args) => name switch
            {
                nameof(IIdentityAdminClient.SetRolePermissionsAsync) or nameof(IIdentityAdminClient.SetUserPermissionsAsync) => await Save.Task,
                nameof(IIdentityAdminClient.GetUsersAsync) => Read<IReadOnlyList<UserSummary>>(Users),
                nameof(IIdentityAdminClient.GetRolesAsync) => Read<IReadOnlyList<RoleSummary>>([Sales, Store]),
                nameof(IIdentityAdminClient.GetPermissionCatalogAsync) => Read<IReadOnlyList<PermissionDefinition>>([new(Key, "Test", "Kart", "Görüntüle", string.Empty)]),
                nameof(IIdentityAdminClient.GetEffectivePermissionsAsync) => Read<IReadOnlyList<EffectivePermission>>([new(Key, false, [])]),
                nameof(IIdentityAdminClient.SetUserStatusAsync) => Status((Guid)args[0]!, (bool)args[1]!),
                _ => throw new NotSupportedException(name),
            }));
            services.AddSingleton(Fake.Of<IDialogService>((name, args) =>
            {
                if (name == nameof(IDialogService.ShowMessageBoxAsync))
                {
                    Questions.Add((string)args[1]!);
                    return Task.FromResult<object>(Answer!);
                }

                Windows++;
                return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Cancel())));
            }));
        });

        private readonly AskingNavigation address = new();

        private readonly Session session = new();

        public ComponentRenderer Screen { get; }

        /// <summary>Follows a link to another page; answers with the page the user is on then.</summary>
        public async Task<string> GoAsync(string page)
        {
            await Screen.RunAsync(() => address.GoAsync(page));
            return Page;
        }

        public string Page => address.ToBaseRelativePath(address.Uri);

        /// <summary>The answer to a save, given when the test says so.</summary>
        public TaskCompletionSource<ApiResult> Save { get; } = new();

        public int SignOuts => session.Ended;

        public Task SignOutAsync() => Screen.RunAsync(() => Screen.Parts<MudMenuItem>().Single().OnClick.InvokeAsync(new()));

        /// <summary>What a user could change on the page: the ticks and the choice of the role (with the button of a new one) or the user; true is open.</summary>
        public IReadOnlyList<bool> Doors(bool roles) => roles
            ? [!Screen.Parts<MudCheckBox<bool>>()[0].Disabled, !Screen.Parts<MudList<Guid>>().Single().Disabled, !Screen.Button("Yeni rol").Disabled]
            : [!Screen.Parts<MudSelect<UserPermissionEffect?>>()[0].Disabled, !UserBox.Disabled];

        /// <summary>What the user says to a question; null is "Vazgeç".</summary>
        public bool? Answer { get; set; }

        public bool Fails { get; set; }

        public IReadOnlyList<UserSummary> Users { get; init; } = [Ayse, Mehmet];

        public List<string> Questions { get; } = [];

        public int Windows { get; private set; }

        public List<(Guid Id, bool Active)> Statuses { get; } = [];

        /// <summary>The role the list itself marks, not the one the page gave it.</summary>
        public Guid RoleShown => Screen.Parts<MudList<Guid>>().Single().GetState(l => l.SelectedValue);

        public Guid? UserShown => UserBox.GetState(b => b.Value);

        public bool Ticked => Screen.Parts<MudCheckBox<bool>>()[0].GetState(b => b.Value);

        public UserPermissionEffect? Effect => Screen.Parts<MudSelect<UserPermissionEffect?>>()[0].GetState(b => b.Value);

        private MudSelect<Guid?> UserBox => Screen.Parts<MudSelect<Guid?>>().Single();

        /// <summary>Taps the role in the list, as the user does: the list marks it before the page hears of it.</summary>
        public Task ChooseRoleAsync(RoleSummary role) => Screen.TapItemAsync<Guid>(role.Name);

        public Task ChooseUserAsync(UserSummary user) => Screen.RunAsync(() => UserBox.SelectOption(user.Id));

        public Task TickAsync() => Screen.RunAsync(() => Screen.Parts<MudCheckBox<bool>>()[0].ValueChanged.InvokeAsync(true));

        public Task GrantAsync() => Screen.RunAsync(() => Screen.Parts<MudSelect<UserPermissionEffect?>>()[0].ValueChanged.InvokeAsync(UserPermissionEffect.Grant));

        public Task PressAsync(string title) => Screen.RunAsync(() =>
            Screen.Parts<MudIconButton>().Single(b => b.UserAttributes.TryGetValue("title", out var said) && title.Equals(said)).OnClick.InvokeAsync(new()));

        private ApiResult<T> Read<T>(T value) => Fails ? ApiResult<T>.Failed(["Bağlantı yok."]) : ApiResult<T>.Success(value);

        private ApiResult<UserSummary> Status(Guid id, bool active)
        {
            Statuses.Add((id, active));
            return Read(Users.Single(u => u.Id == id) with { IsActive = active });
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    private sealed class Session : IAuthClient
    {
        public int Ended { get; private set; }

        public Task<LoginOutcome> LoginAsync(string userName, string password) => throw new NotSupportedException();

        public Task LogoutAsync()
        {
            Ended++;
            return Task.CompletedTask;
        }
    }

    /// <summary>Asks the page before it goes, as the browser's navigation does.</summary>
    private sealed class AskingNavigation : NavigationManager
    {
        public AskingNavigation() => Initialize("https://localhost/", "https://localhost/");

        public async Task GoAsync(string page)
        {
            var target = ToAbsoluteUri(page).ToString();
            if (await NotifyLocationChangingAsync(target, null, isNavigationIntercepted: false))
            {
                Uri = target;
            }
        }

        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).ToString();

        protected override void SetNavigationLockState(bool value)
        {
        }
    }
}
