using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Pages.PersonalPermissions;

namespace Otomasyon.IntegrationTests;

/// <summary>Kişisel izinler while the permissions of a user are still on their way: the user chosen last is the one shown and saved.</summary>
public sealed class PersonalPermissionsRaceTests
{
    private const string Key = "Test.Card.View";

    private static readonly UserSummary Ayse = User("ayse", "Ayşe Yılmaz");
    private static readonly UserSummary Mehmet = User("mehmet", "Mehmet Demir");

    private static UserSummary User(string name, string fullName) => new(Guid.NewGuid(), name, fullName, null, null, true, default, null, null, null, []);

    /// <summary>The slower answer about the first user comes after the second one is shown; also when it is a failure.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_slower_answer_about_the_user_before_is_dropped(bool fails)
    {
        var slow = new TaskCompletionSource<bool>();
        List<Guid> saved = [];
        await using var screen = ComponentRenderer.CreateFor([IdentityPermissions.UsersView, IdentityPermissions.UsersManage], services =>
        {
            services.AddSingleton<NavigationManager, LockedNavigation>();
            services.AddSingleton(Fake.Of<IIdentityAdminClient>(async (name, args) =>
            {
                switch (name)
                {
                    case nameof(IIdentityAdminClient.GetUsersAsync):
                        return Of<IReadOnlyList<UserSummary>>([Ayse, Mehmet]);
                    case nameof(IIdentityAdminClient.GetPermissionCatalogAsync):
                        return Of<IReadOnlyList<PermissionDefinition>>([new(Key, "Test", "Kart", "Görüntüle", string.Empty)]);
                    case nameof(IIdentityAdminClient.GetEffectivePermissionsAsync) when (Guid)args[0]! == Ayse.Id:
                        return await slow.Task
                            ? ApiResult<IReadOnlyList<EffectivePermission>>.Failed(["Bağlantı yok."])
                            : Of<IReadOnlyList<EffectivePermission>>([new(Key, true, [new(PermissionSourceKind.UserGrant, null)])]);
                    case nameof(IIdentityAdminClient.GetEffectivePermissionsAsync):
                        return Of<IReadOnlyList<EffectivePermission>>([new(Key, false, [])]);
                    case nameof(IIdentityAdminClient.SetUserPermissionsAsync):
                        saved.Add((Guid)args[0]!);
                        return ApiResult.Ok;
                    default:
                        throw new NotSupportedException(name);
                }
            }));
        });
        var page = await screen.ShowAsync<PersonalPermissionsPage>([]);
        MudSelect<Guid?> Box() => screen.Parts<MudSelect<Guid?>>().Single();
        MudSelect<UserPermissionEffect?> Effect() => screen.Parts<MudSelect<UserPermissionEffect?>>()[0];

        var first = screen.RunAsync(() => Box().SelectOption(Ayse.Id));
        await screen.RunAsync(() => Box().SelectOption(Mehmet.Id));
        slow.SetResult(fails);
        await first;

        // Mehmet's own permissions, not Ayşe's "Ver", and no error about somebody else.
        Assert.Equal((Mehmet.Id, null), (Box().GetState(b => b.Value), Effect().GetState(b => b.Value)));
        Assert.DoesNotContain("Bağlantı yok.", await screen.HtmlAsync(page), StringComparison.Ordinal);

        await screen.RunAsync(() => Effect().ValueChanged.InvokeAsync(UserPermissionEffect.Grant));
        await screen.ClickAsync("Kaydet");
        Assert.Equal([Mehmet.Id], saved);
    }

    private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

    /// <summary>The page asks before it is left; nobody leaves it here.</summary>
    private sealed class LockedNavigation : NavigationManager
    {
        public LockedNavigation() => Initialize("https://localhost/", "https://localhost/");

        protected override void SetNavigationLockState(bool value)
        {
        }
    }
}
