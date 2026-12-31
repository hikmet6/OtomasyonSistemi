using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Pages.Parties;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>The company card (Firma Kartı), drawn whole: what each permission shows, what its windows send, and what a signal brings.</summary>
public sealed class PartyCardScreenTests
{
    private const string Refusal = "Kayıt siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";
    private const string NotRead = "Cari okunamadı.";
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly byte[] Opened = [1, 2, 3, 4, 5, 6, 7, 8];

    /// <summary>01.01.2027 14:30 in Istanbul.</summary>
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 11, 30, 20, TimeSpan.Zero);

    private static readonly ContactInfo Ali = new(Guid.NewGuid(), Party, "Ali Veli", "Satın alma", "0532 111", "0216 222", "ali@ornek.com.tr", "Kişi notu", true, Opened);
    private static readonly ContactInfo Gone = new(Guid.NewGuid(), Party, "Eski Kişi", null, null, null, null, null, false, Opened);

    private static readonly ActivityInfo Visit = new(
        Guid.NewGuid(), Party, ActivityKind.Visit, Now.AddDays(-1), Gone.Id, "Eski Kişi", "Depo gezildi", Now.AddDays(-1), "Ayşe Kaya", Now, "Can Er", Opened);

    private static readonly string[] Everything =
    [
        PartiesPermissions.PartiesView, PartiesPermissions.PartiesDetails, PartiesPermissions.PartiesManage, CrmPermissions.ContactsView, CrmPermissions.ContactsDetails,
        CrmPermissions.ContactsManage, CrmPermissions.ActivitiesView, CrmPermissions.ActivitiesManage,
    ];

    [Fact]
    public async Task Everything_is_shown_to_who_may_see_it()
    {
        await using var place = new Place(Everything);
        var html = await place.OpenAsync();

        Assert.All(
            ["Çelik Rulman", "C-000007", "Müşteri", "Pasif", "1111111114", "Kartı düzenle", "İlgili Kişiler", "Ali Veli", "0532 111", "Kişi notu", "Yeni kişi",
             "Aktiviteler", "Ziyaret", "31.12.2026 14:30", "Depo gezildi", "Ayşe Kaya · düzenlendi: Can Er, 01.01.2027 14:30", "Yeni aktivite"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_their_permissions_the_parts_are_neither_shown_nor_asked_for()
    {
        await using var place = new Place(PartiesPermissions.PartiesView);
        var html = await place.OpenAsync();

        Assert.Contains("Çelik Rulman", html, StringComparison.Ordinal);
        Assert.All(["VKN", "Kartı düzenle", "İlgili Kişiler", "Aktiviteler"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        Assert.Equal([], place.Calls);
    }

    [Fact]
    public async Task A_viewer_sees_names_and_roles_without_columns_for_the_rest_and_no_buttons()
    {
        await using var place = new Place(PartiesPermissions.PartiesView, CrmPermissions.ContactsView, CrmPermissions.ActivitiesView);
        var html = await place.OpenAsync();

        Assert.All(["Ali Veli", "Satın alma", "Depo gezildi"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.All(["Cep telefonu", "E-posta", "Yeni kişi", "Yeni aktivite", "Aktiviteyi sil", "Pasife al"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    /// <summary>A lost answer is sent again under the same key; a changed form gets another.</summary>
    [Fact]
    public async Task The_new_person_window_sends_the_same_form_under_the_same_key()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();
        await place.PressAsync("Yeni kişi");
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Contacts);

        await place.Screen.TypeAsync("Ad soyad", "Zeynep Ak");
        place.Loses = true;
        await place.Screen.ClickAsync("Kaydet");
        place.Loses = false;
        await place.Screen.ClickAsync("Kaydet");
        await place.Screen.TypeAsync("Görevi", "Müdür");
        place.Refuses = false;
        await place.Screen.ClickAsync("Kaydet");

        Assert.Equal(["Zeynep Ak", "Zeynep Ak", "Zeynep Ak"], place.Contacts.Select(c => c.FullName));
        Assert.NotNull(place.Contacts[0].IdempotencyKey);
        Assert.Equal(place.Contacts[0].IdempotencyKey, place.Contacts[1].IdempotencyKey);
        Assert.NotEqual(place.Contacts[1].IdempotencyKey, place.Contacts[2].IdempotencyKey);
        await place.UntilAsync(() => place.Calls.Count(c => c == nameof(ICrmClient.GetContactsAsync)) == 2);
    }

    [Fact]
    public async Task The_edit_windows_send_the_version_they_opened_and_say_why_they_were_refused()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();

        await place.PressIconAsync("Kişiyi düzenle");
        await place.Screen.TypeAsync("Cep telefonu", "");
        await place.Screen.ClickAsync("Kaydet");
        Assert.Contains(Refusal, await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync("Vazgeç");
        await place.PressIconAsync("Aktiviteyi düzenle");
        await place.Screen.ClickAsync("Kaydet");

        var person = Assert.Single(place.Contacts);
        Assert.Equal(("Ali Veli", "Satın alma", "0216 222", true), (person.FullName, person.Role, person.Phone, person.IsActive));
        Assert.True(string.IsNullOrEmpty(person.Mobile));
        Assert.Equal(Opened, person.RowVersion);
        // The passive person on it stays chosen, and so does the moment, to the minute.
        var activity = Assert.Single(place.Activities);
        Assert.Equal((ActivityKind.Visit, Gone.Id, "Depo gezildi"), (activity.Kind, activity.ContactId, activity.Text));
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 11, 30, 0, TimeSpan.Zero), activity.OccurredAt.ToUniversalTime());
        Assert.Equal(Opened, activity.RowVersion);
    }

    /// <summary>The person was hidden when the record was read: the form says so instead of sending "nobody".</summary>
    [Fact]
    public async Task An_edit_says_whether_the_person_was_shown()
    {
        await using var place = new Place(Everything);
        place.Page = _ => new([Visit with { ContactId = null, ContactName = null, ContactShown = false }], 1);
        await place.OpenAsync();

        await place.PressIconAsync("Aktiviteyi düzenle");
        await place.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(place.Activities);
        Assert.Equal((null, false), (sent.ContactId, sent.ContactShown));
    }

    /// <summary>Neither Esc nor the backdrop closes a window that sends; left meanwhile, the page neither speaks nor reads.</summary>
    [Theory]
    [InlineData("Kişiyi düzenle")]
    [InlineData("Aktiviteyi düzenle")]
    public async Task A_window_is_held_while_it_saves_and_the_left_page_stays_quiet(string button)
    {
        await using var place = new Place(Everything) { Refuses = false };
        await place.OpenAsync();
        await place.PressIconAsync(button);
        Assert.True(place.Window.Options.CloseOnEscapeKey ?? true);
        var answer = new TaskCompletionSource();
        place.Write = answer.Task;

        var saving = place.Screen.ClickAsync("Kaydet");
        await place.UntilAsync(() => place.Window.Options is { CloseOnEscapeKey: false, BackdropClick: false });
        Assert.True(place.Screen.Button("Vazgeç", first: false).Disabled);
        await place.Screen.LeaveAsync<PartyCardPage>();
        place.Calls.Clear();
        answer.SetResult();
        await saving;

        await place.UntilAsync(() => place.Screen.Parts<MudDialogContainer>().Count == 0);
        Assert.Empty(place.Calls);
        Assert.Empty(place.Screen.Service<ISnackbar>().ShownSnackbars);
    }

    [Fact]
    public async Task A_deletion_answered_after_the_page_was_left_is_quiet()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();
        var answer = new TaskCompletionSource();
        place.Write = answer.Task;
        await place.PressIconAsync("Aktiviteyi sil");
        await place.Screen.ClickAsync("Sil");
        await place.UntilAsync(() => place.Deleted.Count == 1);

        await place.Screen.LeaveAsync<PartyCardPage>();
        place.Calls.Clear();
        answer.SetResult();
        await place.Screen.RunAsync(() => Task.CompletedTask);

        Assert.Empty(place.Calls);
        Assert.Empty(place.Screen.Service<ISnackbar>().ShownSnackbars);
    }

    [Fact]
    public async Task The_error_of_one_card_goes_when_the_next_is_asked_for()
    {
        await using var place = new Place(Everything) { CardFails = true };
        Assert.Contains(NotRead, await place.OpenAsync(), StringComparison.Ordinal);
        var late = new TaskCompletionSource();
        (place.Card, place.CardFails) = (late.Task, false);

        var next = place.Screen.RunAsync(() => place.Screen.Root<PartyCardPage>().SetParametersAsync(
            ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(PartyCardPage.Id)] = Guid.NewGuid() })));
        Assert.DoesNotContain(NotRead, await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.NotEmpty(place.Screen.Parts<MudProgressLinear>());

        late.SetResult();
        await next;
        Assert.Contains("Çelik Rulman", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_activity_starts_now_in_Istanbul_and_takes_the_time_typed()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();
        await place.PressAsync("Yeni aktivite");
        Assert.Contains("14:30", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(["Ali Veli"], (await place.ChoicesAsync()).Where(name => name != "Seçilmedi"));

        await place.Screen.TypeAsync("Açıklama", "Arandı");
        await place.Screen.TypeAsync("Saat", "25:00");
        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Activities);
        await place.Screen.TypeAsync("Saat", "9:05");
        await place.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(place.Activities);
        Assert.Equal((IstanbulTime.At(new DateOnly(2027, 1, 1), new TimeOnly(9, 5)), "Arandı", ActivityKind.Phone, null), (sent.OccurredAt, sent.Text, sent.Kind, sent.ContactId));
        Assert.NotNull(sent.IdempotencyKey);
    }

    [Fact]
    public async Task Pasife_al_sends_the_whole_person_with_its_version()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();

        await place.PressIconAsync("Pasife al");

        Assert.Equal(new SaveContactRequest("Ali Veli", "Satın alma", "0532 111", "0216 222", "ali@ornek.com.tr", "Kişi notu", false, Opened), Assert.Single(place.Contacts));
    }

    [Fact]
    public async Task An_activity_is_deleted_only_after_it_was_agreed_to()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();

        await place.PressIconAsync("Aktiviteyi sil");
        await place.Screen.ClickAsync("Vazgeç");
        Assert.DoesNotContain(nameof(ICrmClient.DeleteActivityAsync), place.Calls);
        await place.PressIconAsync("Aktiviteyi sil");
        await place.Screen.ClickAsync("Sil");

        await place.UntilAsync(() => place.Deleted.Count > 0);
        Assert.Equal((Party, Visit.Id, new DeleteActivityRequest(Opened)), Assert.Single(place.Deleted));
    }

    /// <summary>A colleague's new activity moved the rows on by one: the next page begins with a row that is shown already.</summary>
    [Fact]
    public async Task A_row_that_comes_again_with_the_next_page_is_shown_once()
    {
        ActivityInfo[] all = [.. Enumerable.Range(1, ActivityLimits.PageSize + 1).Select(i => Visit with { Id = Guid.NewGuid(), Text = $"Kayıt {i:00}." })];
        await using var place = new Place(Everything);
        place.Page = skip => skip == 0 ? new(all[..ActivityLimits.PageSize], all.Length) : new(all[(ActivityLimits.PageSize - 1)..], all.Length + 1);
        await place.OpenAsync();

        await place.Screen.RunAsync(() => place.Screen.Parts<MudButton>().Single(b => b.Class?.Contains("search-more", StringComparison.Ordinal) == true).OnClick.InvokeAsync(new()));

        var html = await place.HtmlAsync();
        Assert.All(all, a => Assert.Equal(2, html.Split(a.Text).Length));
        Assert.DoesNotContain("Daha fazla göster", html, StringComparison.Ordinal);
        Assert.Contains(LiveTexts.Refresh, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_signal_of_this_company_reads_both_parts_again_and_one_of_another_does_not()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();
        place.Calls.Clear();

        place.Live.Send(new LiveSignal(LiveTopic.PartyCrm, [], [], [], Guid.NewGuid()));
        await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        Assert.Empty(place.Calls);

        place.Live.Send(new LiveSignal(LiveTopic.PartyCrm, [], [], [], Party));
        await place.UntilAsync(() => place.Calls.Count == 2);
        Assert.Equal([nameof(ICrmClient.GetActivitiesAsync), nameof(ICrmClient.GetContactsAsync)], place.Calls.Order(StringComparer.Ordinal));
    }

    /// <summary>The card read for its window comes after the page was left: no window opens and nothing is said (T2-06, P-4).</summary>
    [Fact]
    public async Task A_card_that_comes_after_the_page_was_left_opens_no_window()
    {
        await using var place = new Place(Everything);
        await place.OpenAsync();
        var late = new TaskCompletionSource();
        place.Card = late.Task;
        var pressed = place.Screen.ClickAsync("Kartı düzenle");

        await place.Screen.LeaveAsync<PartyCardPage>();
        late.SetResult();
        await pressed;

        Assert.Empty(place.Screen.Parts<MudDialogContainer>());
        Assert.Empty(place.Screen.Service<ISnackbar>().ShownSnackbars);
    }

    [Fact]
    public async Task The_list_links_each_title_to_its_card()
    {
        await using var screen = ComponentRenderer.CreateFor([PartiesPermissions.PartiesView], services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg);
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(System.Reflection.DispatchProxy.Create<IFileDownloader, FieldMessageTests.NoCalls>());
            services.AddSingleton(Fake.Of<IPartiesClient>((_, _) => Task.FromResult<object>(
                ApiResult<IReadOnlyList<PartyListItem>>.Success([new(Party, "C-000007", "Çelik Rulman", PartyKind.Company, true, false, true)]))));
        });

        var html = await screen.HtmlAsync(await screen.ShowAsync<PartiesPage>([]));

        Assert.Matches($"<a[^>]*(touch-link[^>]*href=\"/cari-kartlar/{Party}\"|href=\"/cari-kartlar/{Party}\"[^>]*touch-link)", html);
    }

    private sealed class Place : IAsyncDisposable
    {
        private HtmlRootComponent page;
        private HtmlRootComponent windows;

        public Place(params string[] permissions) => Screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg);
            services.AddSingleton<TimeProvider>(new Standing());
            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton(Fake.Of<IPartiesClient>(async (_, args) =>
            {
                var fails = CardFails;
                await Card;
                return fails ? ApiResult<PartySummary>.Failed([NotRead]) : ApiResult<PartySummary>.Success(
                    new((Guid)args[0]!, "C-000007", "Çelik Rulman", PartyKind.Company, "1111111114", "Kadıköy", null, null, null, true, false, false, Now, null, Opened));
            }));
            services.AddSingleton(Fake.Of<ICrmClient>(async (name, args) =>
            {
                Calls.Add(name);
                var answer = Answer(name, args);
                if (!name.StartsWith("Get", StringComparison.Ordinal))
                {
                    await Write;
                }

                return answer;
            }));
        });

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        public List<string> Calls { get; } = [];

        public List<SaveContactRequest> Contacts { get; } = [];

        public List<SaveActivityRequest> Activities { get; } = [];

        /// <summary>The activities after so many.</summary>
        public Func<int, ActivityPage> Page { get; set; } = _ => new([Visit], 1);

        /// <summary>The party card is answered once this is done.</summary>
        public Task Card { get; set; } = Task.CompletedTask;

        public bool CardFails { get; set; }

        /// <summary>Whatever is written is answered once this is done.</summary>
        public Task Write { get; set; } = Task.CompletedTask;

        public List<(Guid Party, Guid Activity, DeleteActivityRequest Request)> Deleted { get; } = [];

        public bool Refuses { get; set; } = true;

        /// <summary>No answer comes for a person that is saved.</summary>
        public bool Loses { get; set; }

        public IMudDialogInstance Window => Screen.Parts<MudDialogContainer>().Single();

        private object Answer(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(ICrmClient.GetContactsAsync):
                    return ApiResult<IReadOnlyList<ContactInfo>>.Success([Ali, Gone]);
                case nameof(ICrmClient.GetActivitiesAsync):
                    return ApiResult<ActivityPage>.Success(Page((int)args[1]!));
                case nameof(ICrmClient.DeleteActivityAsync):
                    Deleted.Add(((Guid)args[0]!, (Guid)args[1]!, (DeleteActivityRequest)args[2]!));
                    return ApiResult.Ok;
                case nameof(ICrmClient.CreateContactAsync) or nameof(ICrmClient.UpdateContactAsync):
                    Contacts.Add((SaveContactRequest)args[^1]!);
                    return Loses ? ApiResult<ContactInfo>.Failed(new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true })
                        : Refuses ? ApiResult<ContactInfo>.Failed([Refusal]) : ApiResult<ContactInfo>.Success(Ali);
                case nameof(ICrmClient.CreateActivityAsync) or nameof(ICrmClient.UpdateActivityAsync):
                    Activities.Add((SaveActivityRequest)args[^1]!);
                    return Refuses ? ApiResult<ActivityInfo>.Failed([Refusal]) : ApiResult<ActivityInfo>.Success(Visit);
                default:
                    throw new NotSupportedException(name);
            }
        }

        public async Task<string> OpenAsync()
        {
            await Screen.ShowAsync<MudPopoverProvider>([]);
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            page = await Screen.ShowAsync<PartyCardPage>(new() { [nameof(PartyCardPage.Id)] = Party });
            return await HtmlAsync();
        }

        public async Task<string> HtmlAsync() => await Screen.HtmlAsync(page) + await Screen.HtmlAsync(windows);

        /// <summary>Presses what opens a window: its handler ends only when the window is closed.</summary>
        public async Task PressAsync(string text)
        {
            var before = Screen.Parts<MudDialogContainer>().Count;
            _ = Screen.ClickAsync(text);
            await UntilAsync(() => Screen.Parts<MudDialogContainer>().Count > before);
        }

        public async Task PressIconAsync(string title)
        {
            var button = Screen.Parts<MudIconButton>().First(b => title.Equals(b.UserAttributes.GetValueOrDefault("title")));
            _ = Screen.RunAsync(() => button.OnClick.InvokeAsync(new()));
            await Screen.RunAsync(() => Task.CompletedTask);
        }

        public Task<List<string>> ChoicesAsync() => Task.FromResult(Screen.Parts<MudSelectItem<Guid?>>()
            .Select(i => i.Value is { } id ? id == Ali.Id ? Ali.FullName : id == Gone.Id ? Gone.FullName : "?" : "Seçilmedi").Distinct().ToList());

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 200 && !done(); i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
            await Screen.RunAsync(() => Task.CompletedTask);
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    private sealed class Standing : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
