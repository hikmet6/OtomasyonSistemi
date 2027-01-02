using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class WorkspacesTests : IDisposable
{
    private readonly Desk desk = new();

    private Workspaces Workspaces => desk.Workspaces;

    private FakeServer Server => desk.Server;

    public void Dispose() => desk.Dispose();

    [Fact]
    public Task The_first_sign_in_opens_a_workspace_with_the_home_view_that_reads_and_listens() => desk.RunAsync(async () =>
    {
        Server.People["ayse"] = FakeServer.Person("ayse", InventoryPermissions.StockView, InventoryPermissions.ReservationsView);
        Server.Waiting["ayse"] = 3;

        var workspace = await desk.SignInAsync("ayse");

        Assert.Equal([workspace], Workspaces.All);
        Assert.Equal(("ayse", null), (workspace.User.UserName, workspace.Locked));
        Assert.Equal([workspace.Tabs.Home], workspace.Tabs.All);
        Assert.True(workspace.Tabs.Home.IsShown);
        Assert.Equal((3, "Tezgâh"), (workspace.Notifications.Unread, workspace.Shell.DeviceLine?.Split(' ')[1]));
        Assert.Equal("Mağaza (MAGAZA)", workspace.Shell.Title);
        Assert.Equal(LiveConnectionState.Connected, workspace.Live.State);
        Assert.Single(desk.Lines);
        Assert.All(Server.Requests.Skip(1), asked => Assert.Equal("Bearer GIZLI-OTURUM-1", asked.Authorization));
    });

    [Fact]
    public Task A_fourth_person_is_refused_before_the_server_is_asked() => desk.RunAsync(async () =>
    {
        await SignInAsync("ayse", "mehmet", "fatma");
        Server.Forget();

        var refused = await Workspaces.SignInAsync("ali", Desk.Password);

        Assert.Equal(
            (SignInStatus.NoRoom, "Bu bilgisayarda en çok 3 kişi açık kalabilir. Önce birinin çalışma alanını kapatın."), (refused.Status, refused.Text));
        Assert.Empty(Server.Requests);
        Assert.Equal(3, Workspaces.All.Count);

        // One of the three is not a fourth, however the name is typed.
        Assert.Equal("ayse", (await desk.SignInAsync(" AYSE ")).User.UserName);
        // And with one of them gone there is room.
        await Workspaces.CloseAsync(Workspaces.All[1]);
        Assert.Equal("ali", (await desk.SignInAsync("ali")).User.UserName);
    });

    [Fact]
    public Task A_name_that_has_passed_to_somebody_else_finds_no_room_and_its_session_is_closed_again() => desk.RunAsync(async () =>
    {
        await SignInAsync("ayse", "mehmet", "fatma");
        Server.People["ayse"] = FakeServer.Person("ayse");
        desk.Computer.CannotWrite = true;

        var refused = await Workspaces.SignInAsync("ayse", Desk.Password);
        await desk.IdleAsync();

        // The server gave this computer a token all the same.
        Assert.Equal((SignInStatus.NoRoom, true), (refused.Status, refused.ComputerNotKept));
        Assert.Equal(3, Workspaces.All.Count);
        Assert.Equal(Enumerable.Range(1, 3).Select(FakeServer.TokenOf), Server.Sessions);
        Assert.Equal("fatma", Workspaces.Front!.User.UserName);
    });

    [Fact]
    public async Task A_session_whose_workspace_cannot_be_built_is_closed_again()
    {
        // The program forgot what it has to bring.
        using var faulty = new Desk(_ => { });
        await faulty.RunAsync(async () =>
        {
            await Assert.ThrowsAsync<AggregateException>(() => faulty.Workspaces.SignInAsync("ayse", Desk.Password));
            await faulty.IdleAsync();

            Assert.Empty(faulty.Workspaces.All);
            Assert.Empty(faulty.Server.Sessions);
        });
    }

    /// <summary>The window makes its view when it hears of the workspace.</summary>
    [Theory]
    [InlineData("front")]
    [InlineData("all")]
    public Task One_that_cannot_be_shown_is_taken_back_with_its_session(string listener) => desk.RunAsync(async () =>
    {
        var fails = true;
        void FailOnce() => _ = fails ? throw new InvalidOperationException("Pencerede hata") : fails;
        if (listener == "front")
        {
            Workspaces.PropertyChanged += (_, _) =>
            {
                if (Workspaces.Front is not null)
                {
                    FailOnce();
                }
            };
        }
        else
        {
            Workspaces.All.CollectionChangedOn(_ => FailOnce());
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Workspaces.SignInAsync("ayse", Desk.Password));
        await desk.IdleAsync();
        Assert.Equal((0, null), (Workspaces.All.Count, Workspaces.Front));
        Assert.Empty(Server.Sessions);

        fails = false;
        Assert.Same(await desk.SignInAsync("ayse"), Assert.Single(Workspaces.All));
    });

    [Fact]
    public Task A_person_is_known_by_the_id_and_not_by_the_name() => desk.RunAsync(async () =>
    {
        var workspace = await desk.SignInAsync("ayse");
        var id = workspace.User.Id;
        Server.People["ayse.yilmaz"] = FakeServer.Person("ayse.yilmaz") with { Id = id };
        Server.People["ayse"] = FakeServer.Person("ayse");

        Assert.Same(workspace, await desk.SignInAsync("ayse.yilmaz"));
        Assert.NotSame(workspace, await desk.SignInAsync("ayse"));
    });

    [Fact]
    public Task The_same_person_at_another_server_is_another() => desk.RunAsync(async () =>
    {
        var here = await desk.SignInAsync("ayse");
        desk.Core.Settings.Server = new Uri("https://baska-sunucu.ornek/");

        Assert.NotSame(here, await desk.SignInAsync("ayse"));
    });

    [Fact]
    public Task Only_one_sign_in_runs_at_a_time() => desk.RunAsync(async () =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        Server.Answer = (asked, _) => asked.Path == FakeServer.LoginPath ? answer.Task : Task.FromResult<HttpResponseMessage?>(null);

        var first = Workspaces.SignInAsync("ayse", Desk.Password);
        var second = await Workspaces.SignInAsync("ayse", Desk.Password);
        answer.SetResult(null);

        Assert.Equal((SignInStatus.Busy, SignInStatus.SignedIn), (second.Status, (await first).Status));
        Assert.Single(Server.To(FakeServer.LoginPath));
        Assert.Equal(SignInStatus.SignedIn, (await Workspaces.SignInAsync("ayse", Desk.Password)).Status);
    });

    [Fact]
    public Task Switching_the_user_locks_and_nobody_is_in_front_until_a_password_is_given() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/stok-durumu");

        Workspaces.SwitchUser();

        Assert.Equal((LockReason.Switched, null), (ayse.Locked, Workspaces.Front));
        Assert.DoesNotContain(ayse.Tabs.All, tab => tab.IsShown);
        Assert.True(desk.Lines[0].Stopped);
        Assert.Equal(LiveConnectionState.Disconnected, ayse.Live.State);
        // The screens were hidden before that: none of them shows a cut that is none.
        Assert.Equal(LiveConnectionState.Connected, page.Services.GetRequiredService<LiveUpdates>().State);

        // Nothing that a page or the window does with its tabs opens it again.
        ayse.Tabs.Activate(ayse.Tabs.Home);
        ayse.Tabs.ShowScreen("/hareketler");
        page.Move("/hareketler");
        Server.Answer = (asked, _) => asked.Path == FakeServer.LoginPath ? FakeServer.Status(HttpStatusCode.Unauthorized) : Task.FromResult<HttpResponseMessage?>(null);
        Assert.Equal(LoginOutcome.InvalidCredentials, (await Workspaces.SignInAsync("ayse", "yanlis")).Refusal);

        Assert.Equal((LockReason.Switched, null), (ayse.Locked, Workspaces.Front));
        Assert.DoesNotContain(ayse.Tabs.All, tab => tab.IsShown);
        Assert.Equal(0, page.Signals + page.Reads);
    });

    [Theory]
    [InlineData("tab")]
    [InlineData("connection")]
    [InlineData("workspace")]
    [InlineData("front")]
    public Task It_is_locked_also_when_a_listener_throws(string listener) => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        ListenBadly(listener, ayse);

        Assert.Throws<InvalidOperationException>(Workspaces.SwitchUser);

        Assert.Equal((LockReason.Switched, null), (ayse.Locked, Workspaces.Front));
        Assert.False(ayse.Tabs.Home.IsShown);
        Assert.True(desk.Lines[0].Stopped);
    });

    [Fact]
    public Task What_was_running_when_the_user_was_switched_ends_as_it_should() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = FakePage.Load(ayse.Tabs.Home, ayse.TabServices);
        var import = new TaskCompletionSource<HttpResponseMessage?>();
        Server.Answer = (asked, _) => asked.Path == "/api/excel" ? import.Task : Task.FromResult<HttpResponseMessage?>(null);

        var running = page.Services.GetRequiredService<HttpClient>().PostAsync("api/excel", null, TestContext.Current.CancellationToken);
        Workspaces.SwitchUser();
        await desk.SignInAsync("mehmet");
        import.SetResult(new HttpResponseMessage(HttpStatusCode.OK));

        Assert.Equal(HttpStatusCode.OK, (await running).StatusCode);
        // Its next step too, in the name of the person who began it.
        Assert.True(await desk.AskAsync(page));
        Assert.Equal("Bearer GIZLI-OTURUM-1", Assert.Single(Server.To("/api/deneme")).Authorization);
    });

    [Fact]
    public Task A_session_that_ends_in_front_locks_the_workspace_where_it_stands() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = FakePage.Load(ayse.Tabs.OpenNew("/siparisler/yeni")!, ayse.TabServices);
        page.Unsaved = new();

        Server.End(1);
        Assert.False(await desk.AskAsync(page));

        Assert.Equal(LockReason.SessionEnded, ayse.Locked);
        Assert.Same(ayse, Workspaces.Front);
        Assert.Equal(["/", "/siparisler/yeni"], ayse.Tabs.All.Select(tab => tab.Address));
        Assert.Empty(page.SentTo);
        Assert.DoesNotContain(ayse.Tabs.All, tab => tab.IsShown);
        Assert.True(desk.Lines[0].Stopped);
        // From here on nobody asks the server any more in vain.
        Server.Forget();
        Assert.False(await desk.AskAsync(page));
        Assert.Empty(Server.Requests);
    });

    [Fact]
    public Task Nobody_else_signs_a_person_out_whose_session_has_ended() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        page.Unsaved = new();
        Server.End(1);
        await desk.AskAsync(page);

        Assert.False(await Workspaces.SignOutAsync());

        Assert.Equal([ayse], Workspaces.All);
        Assert.Equal((2, 0), (ayse.Tabs.All.Count, page.Questions));
    });

    [Fact]
    public Task The_same_person_finds_everything_as_it_was_and_each_tab_reads_once() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var behind = FakePage.Load(ayse.Tabs.OpenNew("/stok-durumu")!, ayse.TabServices);
        var front = FakePage.Load(ayse.Tabs.OpenNew("/siparisler/yeni")!, ayse.TabServices);
        front.Unsaved = new();
        Server.End(1);
        await desk.AskAsync(front);
        var mehmet = await desk.SignInAsync("mehmet");
        Assert.Equal((LockReason.SessionEnded, null), (ayse.Locked, mehmet.Locked));

        Assert.Same(ayse, await desk.SignInAsync("ayse"));

        Assert.Equal((null, LockReason.Switched), (ayse.Locked, mehmet.Locked));
        Assert.Same(ayse, Workspaces.Front);
        Assert.Equal(["/", "/stok-durumu", "/siparisler/yeni"], ayse.Tabs.All.Select(tab => tab.Address));
        Assert.True(ayse.Tabs.All[2].IsShown);
        Assert.Equal((0, 0), (front.SentTo.Count, front.Questions));
        Assert.False(front.Unsaved.Task.IsCompleted);
        Assert.Equal((1, 0), (front.Reads, behind.Reads));

        ayse.Tabs.Activate(ayse.Tabs.All[1]);
        desk.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal((1, 1), (front.Reads, behind.Reads));

        // From now on everything goes in the name of the new session, the live connection too.
        Assert.True(await desk.AskAsync(front));
        Assert.Equal("Bearer GIZLI-OTURUM-3", Server.To("/api/deneme")[^1].Authorization);
        Assert.Equal([false, true, true], desk.Lines.Select(line => line.Session!.IsLive));
    });

    [Fact]
    public Task The_old_session_is_closed_on_the_server_and_a_late_word_of_it_changes_nothing() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = FakePage.Load(ayse.Tabs.Home, ayse.TabServices);
        var late = new TaskCompletionSource<HttpResponseMessage?>();
        Server.Answer = (asked, _) => asked.Path == "/api/gec" ? late.Task : Task.FromResult<HttpResponseMessage?>(null);
        var asking = page.Services.GetRequiredService<HttpClient>().GetAsync("api/gec", TestContext.Current.CancellationToken);

        Workspaces.SwitchUser();
        await desk.SignInAsync("ayse");
        Assert.Equal([FakeServer.TokenOf(2)], Server.Sessions);

        late.SetResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        Assert.Equal(HttpStatusCode.Unauthorized, (await asking).StatusCode);
        await desk.IdleAsync();

        Assert.Null(ayse.Locked);
        Assert.True(await desk.AskAsync(page));
    });

    [Fact]
    public Task With_a_new_session_come_the_permissions_as_they_are_now() => desk.RunAsync(async () =>
    {
        Server.People["ayse"] = FakeServer.Person("ayse", InventoryPermissions.ReservationsView);
        var ayse = await desk.SignInAsync("ayse");
        Assert.Equal(0, ayse.Pending.Total);
        List<string?> changed = [];
        ayse.PropertyChanged += (_, change) => changed.Add(change.PropertyName);

        Server.People["ayse"] = ayse.User with { Permissions = [InventoryPermissions.ReservationsView, InventoryPermissions.StockView, PickListPermissions.Execute] };
        Server.Waiting["ayse"] = 4;
        await desk.SignInAsync("ayse");

        Assert.Equal(4, ayse.Pending.Total);
        Assert.Equal(4, ayse.Notifications.Unread);
        Assert.Equal("Mağaza (MAGAZA)", ayse.Shell.Title);
        Assert.Contains(nameof(ayse.User), changed);
    });

    [Fact]
    public Task A_session_that_ends_behind_changes_nothing_for_the_person_at_work() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = FakePage.Load(ayse.Tabs.Home, ayse.TabServices);
        var mehmet = await desk.SignInAsync("mehmet");

        Server.End(1);
        Assert.False(await desk.AskAsync(page));

        Assert.Equal((LockReason.Switched, null), (ayse.Locked, mehmet.Locked));
        Assert.Same(mehmet, Workspaces.Front);
        Assert.True(mehmet.Tabs.Home.IsShown);
    });

    [Fact]
    public Task Only_pages_from_before_other_permissions_are_marked_and_only_as_long_as_they_are_there() => desk.RunAsync(async () =>
    {
        var before = FakeServer.Person("ayse", "a.gor", "b.gor");
        Server.People["ayse"] = before;
        var ayse = await desk.SignInAsync("ayse");
        var (filtered, goes) = (Open(ayse, "/a"), Open(ayse, "/b"));
        Open(ayse, "/c");
        ayse.Tabs.OpenNew("/sayfasi-yolda");

        Server.People["ayse"] = before with { Permissions = ["b.gor", "a.gor"] };
        await desk.SignInAsync("ayse");
        Assert.Empty(Marked());

        Server.People["ayse"] = before with { Permissions = ["a.gor"] };
        await desk.SignInAsync("ayse");
        Assert.Equal(["/a", "/b", "/c"], Marked());

        filtered.Move("/a?durum=toplanacak");
        goes.Move("/d");
        Assert.Equal(["/a?durum=toplanacak", "/c"], Marked());
        ayse.Tabs.All[3].StartsAnew();
        Assert.Equal(["/a?durum=toplanacak"], Marked());

        IEnumerable<string> Marked() => ayse.Tabs.All.Where(tab => tab.HasOldPermissions).Select(tab => tab.Address);
    });

    /// <summary>"Sıradaki raf" goes from one count to the next in the same tab, and Blazor keeps the page it has built and gives it another id.</summary>
    [Fact]
    public Task A_page_from_before_other_permissions_stays_marked_when_it_shows_the_next_count() => desk.RunAsync(async () =>
    {
        var before = FakeServer.Person("ayse", "a.gor");
        Server.People["ayse"] = before;
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, $"/sayim/{Guid.NewGuid()}");
        Server.People["ayse"] = before with { Permissions = ["a.gor", "b.gor"] };
        await desk.SignInAsync("ayse");

        page.Move($"/sayim/{Guid.NewGuid()}?durum=toplanacak");
        Assert.True(ayse.Tabs.Active.HasOldPermissions);
        page.Move("/sayim");
        Assert.False(ayse.Tabs.Active.HasOldPermissions);
    });

    [Fact]
    public Task Signing_out_asks_every_tab_that_has_a_question_until_one_stays() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var (quiet, first, second, last) = (Open(ayse, "/a"), Open(ayse, "/b"), Open(ayse, "/c"), Open(ayse, "/d"));
        ayse.Tabs.Activate(ayse.Tabs.Home);
        first.Unsaved = new();
        second.Unsaved = new();
        last.Unsaved = new();

        var leaving = Workspaces.SignOutAsync();
        Assert.Equal("/b", ayse.Tabs.Active.Address);
        first.Unsaved.SetResult(true);
        await desk.IdleAsync();
        Assert.Equal("/c", ayse.Tabs.Active.Address);
        second.Unsaved.SetResult(false);

        Assert.False(await leaving);
        Assert.Equal((1, 1, 1, 0), (quiet.Questions, first.Questions, second.Questions, last.Questions));
        Assert.Same(ayse, Workspaces.Front);
        Assert.Equal(5, ayse.Tabs.All.Count);
        Assert.Empty(Server.To(FakeServer.LogoutPath));
    });

    /// <summary>A question stands in its own tab. In all the others the person can go on working.</summary>
    [Fact]
    public Task What_is_typed_in_other_tabs_while_one_asks_is_asked_about_too() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var (before, asking) = (Open(ayse, "/a"), Open(ayse, "/b"));
        asking.Unsaved = new();

        var leaving = Workspaces.SignOutAsync();
        before.Unsaved = new();
        var opened = Open(ayse, "/c");
        opened.Unsaved = new();
        asking.Unsaved.SetResult(true);
        await desk.IdleAsync();
        Assert.Equal("/a", ayse.Tabs.Active.Address);
        before.Unsaved.SetResult(true);
        await desk.IdleAsync();
        Assert.Equal("/c", ayse.Tabs.Active.Address);
        opened.Unsaved.SetResult(false);

        Assert.False(await leaving);
        // Whoever has answered is not asked again.
        Assert.Equal((2, 1, 1), (before.Questions, asking.Questions, opened.Questions));
        Assert.Equal(4, ayse.Tabs.All.Count);
    });

    [Fact]
    public Task Then_the_session_is_closed_on_the_server_and_everything_of_the_person_here() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        page.Unsaved = new();

        var leaving = Workspaces.SignOutAsync();
        page.Unsaved.SetResult(true);

        Assert.True(await leaving);
        Assert.Null(Workspaces.Front);
        Assert.Empty(Workspaces.All);
        Assert.Empty(ayse.Tabs.All);
        Assert.Empty(Server.Sessions);
        Assert.True(desk.Lines[0].Stopped);
        Assert.Null(ayse.Notifications.Unread);
        Assert.False(await Workspaces.SignOutAsync());
    });

    [Theory]
    [InlineData("tab")]
    [InlineData("connection")]
    [InlineData("tabs")]
    [InlineData("all")]
    [InlineData("front")]
    public Task A_person_is_signed_out_also_when_a_listener_throws(string listener) => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        ListenBadly(listener, ayse);

        await Assert.ThrowsAsync<InvalidOperationException>(Workspaces.SignOutAsync);
        await desk.IdleAsync();

        Assert.Empty(Server.Sessions);
        Assert.Equal((0, null), (Workspaces.All.Count, Workspaces.Front));
        Assert.True(desk.Lines[0].Stopped);
    });

    [Fact]
    public Task Without_the_server_a_person_is_signed_out_here_all_the_same() => desk.RunAsync(async () =>
    {
        await desk.SignInAsync("ayse");
        Server.Answer = (_, _) => throw new HttpRequestException("bağlantı yok");

        Assert.True(await Workspaces.SignOutAsync());

        Assert.Empty(Workspaces.All);
    });

    [Fact]
    public Task A_question_that_was_open_when_the_workspace_was_locked_ends_nothing() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        page.Unsaved = new();

        var (leaving, mayLeave) = (Workspaces.SignOutAsync(), Workspaces.MayLeaveAsync());
        Server.End(1);
        await desk.AskAsync(page);

        // At once, though nobody can answer it now.
        Assert.False(await leaving);
        Assert.False(await mayLeave);
        await desk.SignInAsync("mehmet");
        page.Unsaved.SetResult(true);
        await desk.IdleAsync();
        Assert.Equal(2, Workspaces.All.Count);
    });

    [Fact]
    public Task A_workspace_that_was_signed_out_by_the_same_answer_keeps_nobody() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        page.Unsaved = new();

        var (leaving, mayLeave, again) = (Workspaces.SignOutAsync(), Workspaces.MayLeaveAsync(), Workspaces.SignOutAsync());
        page.Unsaved.SetResult(true);

        Assert.True(await leaving);
        Assert.True(await mayLeave);
        Assert.True(await again);
        Assert.Equal((1, 0), (page.Questions, Workspaces.All.Count));
    });

    /// <summary>The program hears of the answer so late that the next person is at work already.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Whoever_is_in_front_by_then_is_asked_for_themselves(bool goes) => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        page.Unsaved = new();
        var leaving = Workspaces.SignOutAsync();
        var (late, ui) = (new LateContext(), SynchronizationContext.Current);
        SynchronizationContext.SetSynchronizationContext(late);
        var (mayLeave, again) = (Workspaces.MayLeaveAsync(), Workspaces.SignOutAsync());
        SynchronizationContext.SetSynchronizationContext(ui);
        page.Unsaved.SetResult(true);
        Assert.True(await leaving);
        var mehmet = await desk.SignInAsync("mehmet");
        var next = Open(mehmet, "/b");
        next.Unsaved = new();

        late.LetGo();

        // Who signs out twice signs nobody else out, and only the end of the program is asked about.
        Assert.Equal((true, false, 1), (again.IsCompletedSuccessfully, mayLeave.IsCompleted, next.Questions));
        next.Unsaved.SetResult(goes);
        Assert.Equal(goes, await mayLeave);
        Assert.Equal([mehmet], Workspaces.All);
    });

    /// <summary>It stands in the page still. Whoever comes back and answers it is not asked by the other tabs: nobody wants to leave any more.</summary>
    [Fact]
    public Task Answered_after_the_lock_it_leads_to_no_further_question() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var (first, second) = (Open(ayse, "/a"), Open(ayse, "/b"));
        (first.Unsaved, second.Unsaved) = (new(), new());
        var leaving = Workspaces.MayLeaveAsync();
        Workspaces.SwitchUser();
        Assert.False(await leaving);
        await desk.SignInAsync("ayse");

        // Wanted again, it is the same question.
        leaving = Workspaces.MayLeaveAsync();
        Assert.Equal((1, 0), (first.Questions, second.Questions));
        Workspaces.SwitchUser();
        Assert.False(await leaving);
        await desk.SignInAsync("ayse");
        first.Unsaved.SetResult(true);
        await desk.IdleAsync();

        Assert.Equal((1, 0, 3), (first.Questions, second.Questions, ayse.Tabs.All.Count));
    });

    [Fact]
    public Task Somebody_elses_locked_workspace_can_be_closed_without_them_and_the_one_at_work_cannot() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        page.Unsaved = new();
        var mehmet = await desk.SignInAsync("mehmet");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Workspaces.CloseAsync(mehmet));
        await Workspaces.CloseAsync(ayse);
        await Workspaces.CloseAsync(ayse);

        Assert.Equal(0, page.Questions);
        Assert.Equal([mehmet], Workspaces.All);
        Assert.Same(mehmet, Workspaces.Front);
        Assert.Equal([FakeServer.TokenOf(2)], Server.Sessions);
        Assert.Single(Server.To(FakeServer.LogoutPath));
    });

    [Fact]
    public Task Leaving_asks_the_one_at_work_and_names_who_else_has_something_open() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var hidden = Open(ayse, "/a");
        hidden.Unsaved = new();
        await desk.SignInAsync("mehmet");
        var fatma = await desk.SignInAsync("fatma");
        var page = Open(fatma, "/b");
        page.Unsaved = new();

        Assert.Equal([ayse], Workspaces.LockedWithTabs);
        var leaving = Workspaces.MayLeaveAsync();
        page.Unsaved.SetResult(false);
        Assert.False(await leaving);
        page.Unsaved = null;
        Assert.True(await Workspaces.MayLeaveAsync());
        Assert.Equal(0, hidden.Questions);
        Assert.Equal(3, Workspaces.All.Count);

        Workspaces.SwitchUser();
        Assert.Equal([ayse, fatma], Workspaces.LockedWithTabs);
        Assert.True(await Workspaces.MayLeaveAsync());
    });

    [Fact]
    public Task Everybody_is_signed_out_together_unasked_and_waited_for_three_seconds_at_most() => desk.RunAsync(async () =>
    {
        await SignInAsync("ayse", "mehmet", "fatma");
        // Whoever closes everything has asked before, or has no time for it: Windows is shutting down.
        var page = Open(Workspaces.Front!, "/a");
        page.Unsaved = new();
        var (first, others) = (new TaskCompletionSource<HttpResponseMessage?>(), new TaskCompletionSource<HttpResponseMessage?>());
        Server.Answer = (asked, _) => asked.Path != FakeServer.LogoutPath ? Task.FromResult<HttpResponseMessage?>(null)
            : asked.Authorization!.EndsWith('1') ? first.Task : others.Task;

        var leaving = Workspaces.CloseAllAsync();
        await desk.IdleAsync();
        Assert.Equal((0, 3), (page.Questions, Server.To(FakeServer.LogoutPath).Count));
        Assert.Empty(Workspaces.All);
        others.SetResult(null);
        await desk.IdleAsync();
        Assert.Equal([FakeServer.TokenOf(1)], Server.Sessions);

        desk.Clock.Advance(TimeSpan.FromSeconds(2.9));
        await desk.IdleAsync();
        Assert.False(leaving.IsCompleted);
        desk.Clock.Advance(TimeSpan.FromSeconds(0.1));
        await leaving;
    });

    [Fact]
    public Task A_sign_in_that_was_waiting_when_everything_was_closed_opens_nothing_and_is_signed_out_too() => desk.RunAsync(async () =>
    {
        await desk.SignInAsync("ayse");
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        Server.Answer = (asked, _) => asked.Path == FakeServer.LoginPath ? answer.Task : Task.FromResult<HttpResponseMessage?>(null);
        var late = Workspaces.SignInAsync("mehmet", Desk.Password);

        var leaving = Workspaces.CloseAllAsync();
        await desk.IdleAsync();
        Assert.False(leaving.IsCompleted);
        answer.SetResult(null);
        await leaving;

        Assert.Empty(Server.Sessions);
        Assert.Empty(Workspaces.All);
        Assert.Equal(SignInStatus.NoAnswer, (await late).Status);
    });

    [Fact]
    public Task Nobody_waits_for_a_sign_in_at_the_server_before_and_its_late_answer_changes_nothing() => desk.RunAsync(async () =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        Server.Answer = (asked, _) => asked.Body.Contains("ayse", StringComparison.Ordinal) ? answer.Task : Task.FromResult<HttpResponseMessage?>(null);
        var late = Workspaces.SignInAsync("ayse", Desk.Password);

        var closing = Workspaces.CloseAllAsync();
        desk.Core.Settings.Server = new Uri("https://baska-sunucu.ornek/");
        var mehmet = await desk.SignInAsync("mehmet");
        answer.SetResult(FakeServer.Json(new DesktopLoginResponse("GIZLI-SON", "GIZLI-BASKA", FakeServer.Person("ayse"))));
        await closing;

        Assert.Equal(SignInStatus.NoAnswer, (await late).Status);
        Assert.Equal((mehmet, null), (Workspaces.Front, mehmet.Locked));
        Assert.Equal([mehmet], Workspaces.All);
        Assert.Equal("Bearer GIZLI-SON", Assert.Single(Server.To(FakeServer.LogoutPath)).Authorization);
        // Each server knows the computer by its own.
        Assert.Equal(("GIZLI-BASKA", "GIZLI-CIHAZ"), (desk.Computer.Token, desk.Computer.Tokens[desk.Core.Settings.Server]));
    });

    [Fact]
    public Task The_end_of_the_program_waits_for_a_session_that_was_replaced_just_before() => desk.RunAsync(async () =>
    {
        await desk.SignInAsync("ayse");
        var old = new TaskCompletionSource<HttpResponseMessage?>();
        Server.Answer = (asked, _) => asked.Path == FakeServer.LogoutPath && asked.Authorization!.EndsWith('1') ? old.Task : Task.FromResult<HttpResponseMessage?>(null);
        await desk.SignInAsync("ayse");

        var leaving = Workspaces.CloseAllAsync();
        await desk.IdleAsync();
        Assert.False(leaving.IsCompleted);
        old.SetResult(null);
        await leaving;

        Assert.Empty(Server.Sessions);
    });

    [Fact]
    public Task Before_another_server_is_worked_with_everything_of_the_one_before_is_closed() => desk.RunAsync(async () =>
    {
        await SignInAsync("ayse", "mehmet");
        var other = new Uri("https://baska-sunucu.ornek/");

        await desk.Core.UseServerAsync(other);

        Assert.Equal((0, null), (Workspaces.All.Count, Workspaces.Front));
        Assert.Empty(Server.Sessions);
        Assert.Equal(["sunucu.ornek", "sunucu.ornek"], Server.To(FakeServer.LogoutPath).Select(asked => asked.Host));
        Assert.Equal(other, desk.Core.Settings.Server);
    });

    [Fact]
    public Task Nobody_waits_for_the_server_before_to_sign_in_at_the_new_one() => desk.RunAsync(async () =>
    {
        await desk.SignInAsync("ayse");
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        Server.Answer = (asked, _) => asked.Path == FakeServer.LogoutPath ? answer.Task : Task.FromResult<HttpResponseMessage?>(null);

        var signingOut = desk.Core.UseServerAsync(new Uri("https://baska-sunucu.ornek/"));
        await desk.SignInAsync("ayse");

        Assert.False(signingOut.IsCompleted);
        Assert.Equal(["sunucu.ornek", "baska-sunucu.ornek"], Server.To(FakeServer.LoginPath).Select(asked => asked.Host));
        answer.SetResult(null);
        await signingOut;
        Assert.Single(Workspaces.All);
    });

    [Fact]
    public Task With_the_server_that_is_worked_with_already_nothing_closes() => desk.RunAsync(async () =>
    {
        var workspace = await desk.SignInAsync("ayse");

        await desk.Core.UseServerAsync(new Uri("https://SUNUCU.ornek"));

        Assert.Equal((workspace, null), (Workspaces.Front, workspace.Locked));
        Assert.Equal(FakeServer.Address, desk.Core.Settings.Server);
    });

    /// <summary>More than half a minute away, or the connection would be taken for a living one that was only cut without a word.</summary>
    [Fact]
    public Task When_the_computer_is_back_only_the_connection_of_the_person_at_work_tries_at_once() => desk.RunAsync(async () =>
    {
        Workspaces.BackAgain();
        await SignInAsync("ayse", "mehmet");

        Workspaces.BackAgain();
        Workspaces.SwitchUser();
        Workspaces.BackAgain();

        Assert.Equal([0, 1], desk.Lines.Select(line => line.Away.Count));
        Assert.True(desk.Lines[1].Away[0] > TimeSpan.FromSeconds(30));
    });

    [Fact]
    public Task The_shared_numbers_are_read_again_on_a_move_when_they_are_older_than_a_minute() => desk.RunAsync(async () =>
    {
        Server.People["ayse"] = FakeServer.Person("ayse", InventoryPermissions.ReservationsView, PickListPermissions.Execute);
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        await desk.IdleAsync();
        Server.Waiting["ayse"] = 7;

        page.Move("/b");
        await desk.IdleAsync();
        Assert.Equal((1, 1), (ayse.Pending.Total, ayse.Notifications.Unread));

        // Far more than the minute: how old they are is counted from the real time of their reading, which a slow computer takes long to come to.
        desk.Clock.Advance(TimeSpan.FromMinutes(5));
        page.Move("/c");
        await desk.IdleAsync();
        Assert.Equal((7, 7), (ayse.Pending.Total, ayse.Notifications.Unread));

        Server.Waiting["ayse"] = 8;
        ayse.Tabs.Activate(ayse.Tabs.Home);
        await desk.IdleAsync();
        Assert.Equal((8, 8), (ayse.Pending.Total, ayse.Notifications.Unread));
    });

    [Fact]
    public Task A_locked_workspace_reads_nothing_by_itself() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var page = Open(ayse, "/a");
        Workspaces.SwitchUser();
        desk.Clock.Advance(TimeSpan.FromMinutes(5));
        Server.Forget();

        page.Move("/b");
        ayse.Tabs.Activate(ayse.Tabs.Home);
        await desk.IdleAsync();

        Assert.Empty(Server.Requests);
    });

    [Fact]
    public Task Locations_that_could_not_be_read_are_asked_for_again_on_the_next_move() => desk.RunAsync(async () =>
    {
        Server.People["ayse"] = FakeServer.Person("ayse", InventoryPermissions.StockView);
        Server.Answer = (asked, _) => asked.Path == "/api/stock/branches" ? FakeServer.Status(HttpStatusCode.InternalServerError) : Task.FromResult<HttpResponseMessage?>(null);
        var ayse = await desk.SignInAsync("ayse");
        Assert.Empty(ayse.Shell.Branches);
        Server.Answer = null;

        Open(ayse, "/a").Move("/b");
        await desk.IdleAsync();

        Assert.Single(ayse.Shell.Branches);
    });

    [Fact]
    public Task A_signal_reaches_the_shared_services_whichever_tab_is_shown() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        var hidden = Open(ayse, "/a");
        ayse.Tabs.Activate(ayse.Tabs.Home);
        Server.Waiting["ayse"] = 9;

        await desk.SendAsync(LiveTopic.Notifications);
        desk.Clock.Advance(TimeSpan.FromSeconds(1));
        await desk.IdleAsync();

        Assert.Equal(9, ayse.Notifications.Unread);
        Assert.Equal(0, hidden.Signals);
    });

    [Fact]
    public Task Nothing_secret_is_in_the_settings_the_log_or_a_text_after_all_of_that() => desk.RunAsync(async () =>
    {
        var ayse = await desk.SignInAsync("ayse");
        Open(ayse, "/a");
        await desk.SignInAsync("mehmet");
        Server.End(1);
        await desk.SignInAsync("ayse");
        Server.Answer = (_, _) => throw new HttpRequestException("bağlantı yok");
        await Workspaces.SignOutAsync();
        await Workspaces.CloseAllAsync();

        string[] texts =
        [
            .. desk.Logs.Lines, desk.SettingsText, ayse.ToString()!, ayse.User.ToString(), Workspaces.ToString()!, desk.Core.ToString()!, desk.Core.SignIn.ToString()!,
        ];
        Assert.NotEmpty(desk.Logs.Lines);
        Assert.Contains("ayse", desk.SettingsText, StringComparison.Ordinal);
        Assert.All(texts, text => Assert.DoesNotContain("GIZLI", text, StringComparison.OrdinalIgnoreCase));
    });

    [Fact]
    public async Task Another_thread_is_refused()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Workspaces.SignInAsync("ayse", Desk.Password));
        await Assert.ThrowsAsync<InvalidOperationException>(Workspaces.SignOutAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(Workspaces.MayLeaveAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(Workspaces.CloseAllAsync);
        Assert.Throws<InvalidOperationException>(Workspaces.SwitchUser);
        Assert.Empty(Server.Requests);
    }

    /// <summary>What is awaited under it goes on when the test says so.</summary>
    private sealed class LateContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> held = [];

        public override void Post(SendOrPostCallback d, object? state) => held.Enqueue((d, state));

        public void LetGo()
        {
            while (held.TryDequeue(out var one))
            {
                one.Callback(one.State);
            }
        }
    }

    private static FakePage Open(Workspace workspace, string address) => FakePage.Load(workspace.Tabs.OpenNew(address)!, workspace.TabServices);

    /// <summary>A window that fails at every news of the kind.</summary>
    private void ListenBadly(string to, Workspace workspace)
    {
        switch (to)
        {
            case "tab":
                workspace.Tabs.Home.PropertyChanged += (_, _) => Fail();
                break;
            case "connection":
                workspace.Live.StateChanged += Fail;
                break;
            case "workspace":
                workspace.PropertyChanged += (_, _) => Fail();
                break;
            case "front":
                Workspaces.PropertyChanged += (_, _) => Fail();
                break;
            case "tabs":
                workspace.Tabs.All.CollectionChangedOn(_ => Fail());
                break;
            case "all":
                Workspaces.All.CollectionChangedOn(_ => Fail());
                break;
        }

        static void Fail() => throw new InvalidOperationException("Pencerede hata");
    }

    private async Task SignInAsync(params string[] names)
    {
        foreach (var name in names)
        {
            await desk.SignInAsync(name);
        }
    }
}
