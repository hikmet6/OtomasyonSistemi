using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The list behind the pages that are read by pages and follow the live signals: which answer goes into it, in what order the
/// answers may come, and when the page is drawn. Pure; what the pages show of it is in <see cref="LivePagedListScreenTests"/>.
/// </summary>
public sealed class LivePagedListTests
{
    private const int PageSize = 3;

    [Fact]
    public async Task An_overtaken_load_is_dropped_even_when_it_failed_or_comes_last()
    {
        var server = new Server();
        var list = server.List();
        Assert.True(list.Loading); // nothing was asked for yet
        var first = list.LoadAsync();
        var second = list.LoadAsync();

        server.Answer(1, "b1", "b2");
        await second;
        server.Refuse(0);
        await first;

        Assert.Equal(["b1", "b2"], list.Items);
        Assert.Equal((9, false, null), (list.Total, list.Loading, list.Error));
        Assert.Equal(["b1,b2"], server.Taken);
        Assert.Equal(0, server.Drawn); // the page's own event draws it
    }

    [Fact]
    public async Task Daha_fazla_overtaken_by_a_load_is_dropped_and_leaves_the_load_in_flight()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var more = list.MoreAsync();
        var load = list.LoadAsync();

        server.Answer(1, "a4");
        await more;
        Assert.True(list.Loading);
        Assert.Equal(["a1", "a2", "a3"], list.Items);

        server.Answer(2, "b1");
        await load;
        Assert.Equal(["b1"], list.Items);
        Assert.Equal([0, 3, 0], server.Skips);
    }

    [Fact]
    public async Task Signals_during_a_load_read_once_after_it()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var more = list.MoreAsync();
        await list.ReloadSilentlyAsync();
        await list.ReloadSilentlyAsync();
        Assert.Equal(2, server.Skips.Count);
        server.Refuse(1);
        await more;

        Assert.Equal([0, 3, 0], server.Skips);
        Assert.False(list.Loading); // the read is a quiet one
        server.Answer(2, "b1");
        Assert.Equal(["b1"], list.Items);
        Assert.Equal((null, 1), (list.Error, server.Drawn));
    }

    [Fact]
    public async Task A_load_reads_for_the_signals_before_it()
    {
        var server = new Server();
        var list = server.List();
        await list.ReloadSilentlyAsync(); // before the page's first load
        Assert.Empty(server.Skips);
        var load = list.LoadAsync();
        server.Answer(0, "a1");
        await load;

        Assert.Single(server.Skips);
    }

    [Fact]
    public async Task Past_the_first_page_a_signal_brings_the_bar_until_the_list_is_loaded()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var more = list.MoreAsync();
        server.Answer(1, "a4");
        await more;

        await list.ReloadSilentlyAsync();
        Assert.Equal((true, 1, 2), (list.Changed, server.Drawn, server.Skips.Count));
        Assert.Equal(["a1", "a2", "a3", "a4"], list.Items);

        var load = list.LoadAsync();
        Assert.False(list.Changed);
        Assert.Equal(4, list.Items.Count); // the rows stand until the answer is in
        server.Answer(2, "b1");
        await load;
        Assert.Equal(["b1"], list.Items);
    }

    /// <summary>"Daha fazla göster" pressed while a signal's read is under way keeps its rows, whichever answer is first; the bar says that the list changed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_quiet_read_does_not_fold_the_list_back(bool moreFirst)
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var quiet = list.ReloadSilentlyAsync();
        var more = list.MoreAsync();
        foreach (var asked in moreFirst ? [2, 1] : new[] { 1, 2 })
        {
            server.Answer(asked, asked == 1 ? ["b1"] : ["a4"]);
        }

        await Task.WhenAll(quiet, more);
        Assert.Equal(["a1", "a2", "a3", "a4"], list.Items);
        Assert.True(list.Changed);
    }

    [Fact]
    public async Task A_quiet_read_overtaken_by_a_load_is_dropped()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var quiet = list.ReloadSilentlyAsync();
        var load = list.LoadAsync();
        server.Answer(2, "c1");
        await load;
        server.Answer(1, "b1");
        await quiet;

        Assert.Equal(["c1"], list.Items);
        Assert.Equal((1, 3), (server.Drawn, server.Skips.Count));
    }

    [Fact]
    public async Task A_failed_quiet_read_keeps_the_list_and_what_was_said()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var quiet = list.ReloadSilentlyAsync();
        server.Refuse(1);
        await quiet;

        Assert.Equal(["a1", "a2", "a3"], list.Items);
        Assert.Equal((9, null, false, 1), (list.Total, list.Error, list.Loading, server.Drawn));
        Assert.Equal(["a1,a2,a3"], server.Taken);
    }

    [Fact]
    public async Task A_failed_load_empties_the_list_and_a_quiet_read_clears_the_error()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var load = list.LoadAsync();
        server.Refuse(1);
        await load;
        Assert.Empty(list.Items);
        Assert.Equal((0, Server.Refused), (list.Total, list.Error));

        var quiet = list.ReloadSilentlyAsync();
        server.Answer(2, "b1");
        await quiet;
        Assert.Equal((9, null), (list.Total, list.Error));
        Assert.Equal(["a1,a2,a3", null, "b1"], server.Taken);
    }

    [Fact]
    public async Task A_good_daha_fazla_takes_the_old_error_away()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var failed = list.MoreAsync();
        server.Refuse(1);
        await failed;
        Assert.Equal((3, 9, Server.Refused), (list.Items.Count, list.Total, list.Error));

        var more = list.MoreAsync();
        Assert.Equal(Server.Refused, list.Error); // until the answer is in
        server.Answer(2, "a4");
        await more;
        Assert.Equal(4, list.Items.Count);
        Assert.Null(list.Error);
        Assert.Equal(["a1,a2,a3", "a4"], server.Taken);
    }

    /// <summary>A row that came in above moved the others on by one, so the next page begins with one shown already.</summary>
    [Fact]
    public async Task A_row_that_comes_again_is_shown_once_and_counts_for_the_next_page()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var more = list.MoreAsync();
        server.Answer(1, "a3", "a4", "a5");
        await more;
        Assert.Equal(["a1", "a2", "a3", "a4", "a5"], list.Items);
        Assert.Equal((true, true), (list.HasMore, list.Changed));

        more = list.MoreAsync();
        server.Answer(2, "a6", "a7", "a8");
        await more;
        Assert.Equal([0, 3, 6], server.Skips);
        Assert.Equal((8, false), (list.Items.Count, list.HasMore)); // all nine were read

        var load = list.LoadAsync();
        server.Answer(3, "b1", "b2", "b3");
        await load;
        Assert.Equal((true, false), (list.HasMore, list.Changed));
        more = list.MoreAsync();
        Assert.Equal(3, server.Skips[^1]);
        server.Answer(4, "b4");
        await more;
        Assert.False(list.Changed);
    }

    /// <summary>A page that brought nothing new still took the list past its first page.</summary>
    [Fact]
    public async Task After_a_page_of_repeated_rows_a_signal_leaves_the_bar()
    {
        var server = new Server();
        var list = await server.LoadedAsync();
        var more = list.MoreAsync();
        server.Answer(1, "a3");
        await more;

        await list.ReloadSilentlyAsync();

        Assert.Equal((true, 2), (list.Changed, server.Skips.Count));
        Assert.Equal(["a1", "a2", "a3"], list.Items);
    }

    private sealed record Page(int Total, IReadOnlyList<string> Items);

    /// <summary>What is asked for, each answered when the test says so, and what the page hears.</summary>
    private sealed class Server
    {
        public const string Refused = "Bağlantı yok.";

        private readonly List<TaskCompletionSource<ApiResult<Page>>> answers = [];

        public List<int> Skips { get; } = [];

        public List<string?> Taken { get; } = [];

        public int Drawn { get; private set; }

        public LivePagedList<string, Page> List() => new(
            PageSize,
            skip =>
            {
                Skips.Add(skip);
                answers.Add(new TaskCompletionSource<ApiResult<Page>>());
                return answers[^1].Task;
            },
            page => (page.Items, page.Total),
            row => row,
            () => Drawn++,
            page => Taken.Add(page is null ? null : string.Join(',', page.Items)));

        public async Task<LivePagedList<string, Page>> LoadedAsync()
        {
            var list = List();
            var load = list.LoadAsync();
            Answer(0, "a1", "a2", "a3");
            await load;
            return list;
        }

        public void Answer(int asked, params string[] items) => answers[asked].SetResult(ApiResult<Page>.Success(new Page(9, items)));

        public void Refuse(int asked) => answers[asked].SetResult(ApiResult<Page>.Failed([Refused]));
    }
}
