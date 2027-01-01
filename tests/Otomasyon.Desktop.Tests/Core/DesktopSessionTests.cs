using System.Net;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.IntegrationTests;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class DesktopSessionTests : IDisposable
{
    private readonly UiPump ui = new();
    private readonly FakeServer server = new();
    private readonly TestLogs logs = new();
    private readonly ManualTimeProvider clock = new();
    private readonly ConnectionPool pool;

    public DesktopSessionTests() => pool = new ConnectionPool("Otomasyon-Masaustu/1.2.3 (Windows 10.0.19045; MAGAZA-PC)", server);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        pool.Dispose();
        ui.Dispose();
        logs.Dispose();
    }

    [Fact]
    public Task Its_requests_carry_the_token_in_the_header_and_nowhere_else() => ui.RunAsync(async () =>
    {
        using var answer = await AskAsync(Open(1), "api/stock");

        var asked = Assert.Single(server.Requests);
        Assert.Equal(("/api/stock", "Bearer GIZLI-OTURUM-1", pool.UserAgent), (asked.Path, asked.Authorization, asked.Agent));
    });

    /// <summary>A screen may show a picture or fetch a file from anywhere, and whoever answers there could work in the person's name with it.</summary>
    [Theory]
    [InlineData("https://baska.ornek/resim.png")]
    [InlineData("//baska.ornek/resim.png")]
    [InlineData("https://alt.sunucu.ornek/resim.png")]
    [InlineData("https://sunucu.ornek@baska.ornek/resim.png")]
    [InlineData("https://sunucu.ornek:8443/resim.png")]
    [InlineData("http://sunucu.ornek/resim.png")]
    public Task What_a_screen_asks_of_another_server_goes_without_the_token(string address) => ui.RunAsync(async () =>
    {
        var session = Open(1);
        using var http = new HttpClient(new CurrentSessionHandler(() => session)) { BaseAddress = FakeServer.Address };

        using var answer = await http.GetAsync(address, Ct);

        Assert.Null(Assert.Single(server.Requests).Authorization);
    });

    [Fact]
    public Task Its_own_server_gets_the_token_however_the_address_is_written() => ui.RunAsync(async () =>
    {
        var session = Open(1);
        using var http = new HttpClient(new CurrentSessionHandler(() => session)) { BaseAddress = FakeServer.Address };

        using var answer = await http.GetAsync("HTTPS://SUNUCU.ornek:443/api/stock", Ct);

        Assert.Equal("Bearer GIZLI-OTURUM-1", Assert.Single(server.Requests).Authorization);
    });

    [Fact]
    public Task An_answer_of_401_ends_it_once_and_on_the_ui_thread_however_many_calls_were_on_their_way() => ui.RunAsync(async () =>
    {
        var session = Open(1);
        List<bool> heard = [];
        session.Ended += () => heard.Add(ui.IsCurrent);
        server.Answer = async (_, _) =>
        {
            // The answers come in on other threads, as those of the real connections do.
            await Task.Delay(1, Ct).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        };

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => AskAsync(session, "api/stock"), Ct)));
        await ui.IdleAsync();

        Assert.Equal([true], heard);
        Assert.False(session.IsLive);
    });

    [Fact]
    public Task A_401_that_comes_late_for_an_old_token_ends_the_old_session_and_not_the_one_opened_after_it() => ui.RunAsync(async () =>
    {
        var (old, next) = (Open(1), Open(2));
        List<string> ended = [];
        old.Ended += () => ended.Add("old");
        next.Ended += () => ended.Add("next");
        var late = new TaskCompletionSource();
        server.Answer = async (asked, _) =>
        {
            if (asked.Authorization != "Bearer GIZLI-OTURUM-1")
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            await late.Task;
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        };

        var waiting = AskAsync(old, "api/live");
        using var fine = await AskAsync(next, "api/stock");
        late.SetResult();
        using var refused = await waiting;
        await ui.IdleAsync();

        Assert.Equal(["old"], ended);
        Assert.True(next.IsLive);
    });

    [Fact]
    public Task Closed_on_purpose_it_raises_nothing_any_more_not_even_for_an_answer_that_is_already_in() => ui.RunAsync(async () =>
    {
        var session = Open(1);
        session.Ended += () => Assert.Fail("A session that was closed here told of its end.");
        server.Answer = (asked, _) => asked.Path == "/api/stock" ? FakeServer.Status(HttpStatusCode.Unauthorized) : Task.FromResult<HttpResponseMessage?>(null);

        // The 401 is in, and its news waits for the thread when the session is closed; then one more comes after it.
        using var before = await AskAsync(session, "api/stock");
        await session.CloseAsync();
        using var after = await AskAsync(session, "api/stock");
        await ui.IdleAsync();
    });

    [Theory]
    [InlineData(HttpStatusCode.OK, false)]
    [InlineData(HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    public Task A_403_ends_it_only_when_the_server_no_longer_knows_who_it_is(HttpStatusCode me, bool ends) => ui.RunAsync(async () =>
    {
        var session = Open(1);
        var ended = false;
        session.Ended += () => ended = true;
        server.Answer = (asked, _) => FakeServer.Status(asked.Path == "/api/auth/me" ? me : HttpStatusCode.Forbidden);

        using var refused = await AskAsync(session, "api/stock");
        await ui.IdleAsync();

        Assert.Equal(ends, ended);
        Assert.Equal("Bearer GIZLI-OTURUM-1", Assert.Single(server.To("/api/auth/me")).Authorization);
    });

    [Fact]
    public Task Closing_signs_out_on_the_server_once_and_waits_for_its_answer() => ui.RunAsync(async () =>
    {
        var session = Open(1);
        var answered = new TaskCompletionSource<HttpResponseMessage?>();
        server.Answer = (_, _) => answered.Task;

        var closing = session.CloseAsync();
        var again = session.CloseAsync();
        await ui.IdleAsync();
        Assert.False(closing.IsCompleted);
        Assert.False(session.IsLive);

        answered.SetResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        await Task.WhenAll(closing, again);

        var asked = Assert.Single(server.Requests);
        Assert.Equal((HttpMethod.Post, FakeServer.LogoutPath, "Bearer GIZLI-OTURUM-1"), (asked.Method, asked.Path, asked.Authorization));
        Assert.Empty(logs.Lines);
    });

    [Fact]
    public Task One_the_server_refused_already_is_signed_out_there_too_since_its_row_may_still_stand() => ui.RunAsync(async () =>
    {
        var session = Open(1);
        server.Answer = (asked, _) => asked.Path == "/api/stock" ? FakeServer.Status(HttpStatusCode.Unauthorized) : Task.FromResult<HttpResponseMessage?>(null);
        using var refused = await AskAsync(session, "api/stock");
        await ui.IdleAsync();
        Assert.False(session.IsLive);

        await session.CloseAsync();

        Assert.Single(server.To(FakeServer.LogoutPath));
    });

    [Fact]
    public Task Closing_gives_up_a_server_that_does_not_answer_after_five_seconds() => ui.RunAsync(async () =>
    {
        server.Answer = async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        };

        var closing = Open(1).CloseAsync();
        clock.Advance(TimeSpan.FromSeconds(4.9));
        await ui.IdleAsync();
        Assert.False(closing.IsCompleted);

        clock.Advance(TimeSpan.FromSeconds(0.1));
        await closing;

        Assert.DoesNotContain("GIZLI", Assert.Single(logs.Lines), StringComparison.Ordinal);
    });

    [Fact]
    public Task Closing_never_fails_and_its_line_in_the_log_shows_no_token() => ui.RunAsync(async () =>
    {
        server.Answer = (asked, _) => throw new HttpRequestException($"Bağlanılamadı: {asked.Path}");
        await Open(1).CloseAsync();
        server.Answer = (_, _) => FakeServer.Status(HttpStatusCode.InternalServerError);
        await Open(2).CloseAsync();

        Assert.Equal(2, logs.Lines.Count);
        Assert.All(logs.Lines, line => Assert.DoesNotContain("GIZLI", line, StringComparison.Ordinal));
    });

    [Fact]
    public void Its_text_shows_no_token() => Assert.DoesNotContain("GIZLI", Open(1).ToString(), StringComparison.Ordinal);

    [Fact]
    public Task The_screens_ask_in_the_name_of_the_session_that_is_there_at_that_moment() => ui.RunAsync(async () =>
    {
        var current = Open(1);
        using var http = new HttpClient(new CurrentSessionHandler(() => current)) { BaseAddress = FakeServer.Address };

        using var first = await http.GetAsync("api/stock", Ct);
        current = Open(2);
        using var second = await http.GetAsync("api/stock", Ct);

        Assert.Equal(["Bearer GIZLI-OTURUM-1", "Bearer GIZLI-OTURUM-2"], server.Requests.Select(asked => asked.Authorization));
    });

    [Fact]
    public Task Without_a_live_session_the_screens_hear_signed_out_without_the_network_and_nobody_is_told_again() => ui.RunAsync(async () =>
    {
        var session = Open(1);
        session.Ended += () => Assert.Fail("The end of a session was told of again.");
        using var http = new HttpClient(new CurrentSessionHandler(() => session)) { BaseAddress = FakeServer.Address };
        await session.CloseAsync();
        server.Forget();

        using var answer = await http.GetAsync("api/stock", Ct);
        await ui.IdleAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        Assert.Empty(server.Requests);
    });

    private static Task<HttpResponseMessage> AskAsync(DesktopSession session, string path) =>
        session.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(FakeServer.Address, path)), Ct);

    private DesktopSession Open(int number) =>
        new(FakeServer.Address, FakeServer.TokenOf(number), FakeServer.Person("ayse"), pool, ui, clock, logs.CreateLogger<DesktopSession>());
}
