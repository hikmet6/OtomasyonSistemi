using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Catalog;
using Otomasyon.Web.Ui.Pages.Equivalence;
using Otomasyon.Web.Ui.Pages.Users;

namespace Otomasyon.IntegrationTests;

/// <summary>Windows whose save replaces a whole set: what could not be read, or has not come yet, is never saved as an empty one.</summary>
public sealed class UnreadSetWindowTests
{
    private static readonly Guid Category = Guid.NewGuid();
    private static readonly Guid Bore = Guid.NewGuid();
    private static readonly EquivalentProduct Member = new(Guid.NewGuid(), "RLM-1", "6205", Guid.NewGuid(), "6205", true);
    private static readonly UserSummary User = new(
        Guid.NewGuid(), "ayse", "Ayşe Yılmaz", null, null, true, DateTimeOffset.UnixEpoch, null, null, null, [new(Guid.NewGuid(), "Depo")]);

    /// <summary>Kaydet waits for the members; when they cannot be read the window says so and reads them again on demand.</summary>
    [Fact]
    public async Task A_group_whose_members_were_not_read_cannot_be_saved()
    {
        var first = new TaskCompletionSource();
        List<Task> answers = [first.Task];
        List<SetEquivalenceGroupMembersRequest> saved = [];
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IEquivalenceClient>(async (name, args) =>
            {
                if (name == nameof(IEquivalenceClient.SetGroupMembersAsync))
                {
                    saved.Add((SetEquivalenceGroupMembersRequest)args[1]!);
                    return ApiResult<IReadOnlyList<EquivalentProduct>>.Failed(["Kaydedilemedi."]);
                }

                await answers[^1];
                return answers.Count == 1 ? ApiResult<IReadOnlyList<EquivalentProduct>>.Failed(["Bağlantı yok."]) : ApiResult<IReadOnlyList<EquivalentProduct>>.Success([Member]);
            }));
        });
        var window = await OpenAsync<GroupMembersDialog>(screen, new() { ["Group"] = new EquivalenceGroupSummary(Guid.NewGuid(), "Gres", null, 1, [1]) });
        Assert.True(screen.Button("Kaydet").Disabled);

        await screen.RunAsync(() => Finish(first));
        var html = await screen.HtmlAsync(window);
        Assert.True(screen.Button("Kaydet").Disabled);
        Assert.Contains("Gruptaki kartlar okunamadı", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Grupta kart yok.", html, StringComparison.Ordinal);

        answers.Add(Task.CompletedTask);
        await screen.ClickAsync("Yeniden dene");
        await screen.ClickAsync("Kaydet");
        Assert.Equal([Member.Id], Assert.Single(saved).ProductIds);

        // The save names the members that were read, also after one was taken out and the first save was refused.
        await screen.RunAsync(() => screen.Parts<MudIconButton>().Single(b => "Gruptan çıkar".Equals(b.UserAttributes.GetValueOrDefault("title"))).OnClick.InvokeAsync(new()));
        await screen.ClickAsync("Kaydet");
        Assert.Empty(saved[1].ProductIds);
        Assert.All(saved, s => Assert.Equal([Member.Id], s.Opened!));
    }

    /// <summary>Without the categories the window does not know which sizes the base code has: it does not send them as none.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_base_code_whose_category_was_not_read_cannot_be_saved(bool read)
    {
        List<SaveBaseCodeRequest> saved = [];
        await using var screen = ComponentRenderer.CreateFor([], services => services.AddSingleton(Fake.Of<ICatalogClient>((name, args) =>
        {
            saved.Add((SaveBaseCodeRequest)args[1]!);
            return Task.FromResult<object>(ApiResult<BaseCodeSummary>.Failed(["Kaydedilemedi."]));
        })));
        IReadOnlyList<CategorySummary> categories = read ? [Bearings] : [];
        var window = await OpenAsync<BaseCodeFormDialog>(screen, new()
        {
            ["BaseCode"] = new BaseCodeSummary(Guid.NewGuid(), "6205", "6205", Category, [new(Bore, 25, null)]),
            ["Categories"] = categories,
        });

        Assert.Equal(!read, screen.Button("Kaydet").Disabled);
        Assert.Equal(!read, (await screen.HtmlAsync(window)).Contains("Kategoriler okunamadı", StringComparison.Ordinal));
        if (read)
        {
            await screen.ClickAsync("Kaydet");
            Assert.Equal(25, Assert.Single(Assert.Single(saved).Values!).NumberValue);
        }
    }

    /// <summary>The roles and the location access of a user, which have always waited for what they show.</summary>
    [Theory]
    [InlineData(typeof(UserRolesDialog))]
    [InlineData(typeof(UserBranchAccessDialog))]
    public async Task The_sets_of_a_user_cannot_be_saved_unread(Type dialog)
    {
        await using var screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<IIdentityAdminClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(IIdentityAdminClient.GetAssignableRolesAsync) => ApiResult<IReadOnlyList<RoleReference>>.Failed(["Bağlantı yok."]),
                nameof(IIdentityAdminClient.GetUserBranchAccessAsync) => ApiResult<IReadOnlyList<UserBranchAccessEntry>>.Failed(["Bağlantı yok."]),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success([]))));
        });
        await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync(dialog, "Kullanıcı", new DialogParameters { ["User"] = User }));

        Assert.True(screen.Button("Kaydet").Disabled);
    }

    private static CategorySummary Bearings => new(
        Category, null, "Rulman", "RLM", false, null, EquivalenceMode.Automatic, [new(Bore, "İç çap", "mm", AttributeValueType.Number, false, true)]);

    private static Task Finish(TaskCompletionSource answer)
    {
        answer.SetResult();
        return Task.CompletedTask;
    }

    private static async Task<HtmlRootComponent> OpenAsync<T>(ComponentRenderer screen, DialogParameters parameters) where T : IComponent
    {
        var window = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<T>("Pencere", parameters));
        return window;
    }
}
