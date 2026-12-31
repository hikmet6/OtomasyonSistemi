using Otomasyon.Web.Ui.Notifications;
using static Otomasyon.IntegrationTests.NotificationDesk;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The notifications of the signed-in person as the bell and the page share them (T2-13): the number and the latest few, a reading
/// that failed is not a zero, a late answer is dropped, and nothing stays after sign-out. Pure, with a client of the test's own.
/// </summary>
public sealed class NotificationFeedTests
{
    private readonly NotificationDesk desk = new() { Items = [.. Enumerable.Range(1, 7).Reverse().Select(id => Item(id))] };
    private readonly NotificationFeed feed;

    public NotificationFeedTests() => feed = new NotificationFeed(desk);

    [Fact]
    public async Task The_number_and_the_latest_five_are_read()
    {
        Assert.False(feed.Loaded);
        Assert.Null(feed.Unread);

        await feed.UseAsync();

        Assert.True(feed.Loaded);
        Assert.Equal(7, feed.Unread);
        Assert.Equal([7, 6, 5, 4, 3], feed.Latest.Select(i => i.Id));
        Assert.Null(feed.Error);
    }

    [Theory]
    [InlineData("summary")]
    [InlineData("list")]
    public async Task A_reading_that_failed_is_no_zero_and_no_empty_list(string call)
    {
        await feed.UseAsync();
        desk.Fails.Add(call);

        await feed.RefreshAsync();

        Assert.True(feed.Loaded);
        Assert.Null(feed.Unread);
        Assert.Empty(feed.Latest);
        Assert.Equal(Lost, feed.Error);

        desk.Fails.Clear();
        await feed.RefreshAsync();
        Assert.Equal((7, null), (feed.Unread, feed.Error));
    }

    [Fact]
    public async Task A_late_answer_does_not_replace_a_newer_one()
    {
        await feed.UseAsync();
        var gate = desk.Gates["summary"] = new TaskCompletionSource();
        var late = feed.RefreshAsync();
        desk.Items = [Item(8), .. desk.Items];

        await feed.RefreshAsync();
        gate.SetResult();
        await late;

        Assert.Equal(8, feed.Unread);
        Assert.Equal(8, feed.Latest[0].Id);
    }

    [Fact]
    public async Task Finished_or_read_ones_are_not_unread()
    {
        await feed.UseAsync();

        Assert.True(feed.IsUnread(Item(1)));
        Assert.False(feed.IsUnread(Item(1, done: "Tamamlandı")));
        Assert.False(feed.IsUnread(Item(1, read: true)));
    }

    [Fact]
    public async Task Reading_one_is_seen_at_once_and_the_number_follows()
    {
        await feed.UseAsync();
        var item = feed.Latest[0];
        var gate = desk.Gates["list"] = new TaskCompletionSource();

        var reading = feed.MarkReadAsync(item);
        Assert.False(feed.IsUnread(item));
        gate.SetResult();
        await reading;

        Assert.Equal(1, desk.Asked("read 7"));
        Assert.Equal(6, feed.Unread);
    }

    [Fact]
    public async Task One_that_is_read_or_being_read_is_not_sent_again()
    {
        await feed.UseAsync();
        var item = feed.Latest[0];
        var gate = desk.Gates["read"] = new TaskCompletionSource();

        // Enter on a link of the menu comes twice: as the key and as the click it makes.
        var first = feed.MarkReadAsync(item);
        await feed.MarkReadAsync(item);
        gate.SetResult();
        await first;
        await feed.MarkReadAsync(item);
        await feed.MarkReadAsync(Item(3, read: true));

        Assert.Equal(["read 7"], desk.Calls.Where(c => c.StartsWith("read", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task One_that_could_not_be_marked_stays_unread_and_can_be_tried_again()
    {
        await feed.UseAsync();
        desk.Fails.Add("read");

        await feed.MarkReadAsync(feed.Latest[0]);
        Assert.True(feed.IsUnread(feed.Latest[0]));
        Assert.Equal(7, feed.Unread);

        desk.Fails.Clear();
        await feed.MarkReadAsync(feed.Latest[0]);
        Assert.Equal(6, feed.Unread);
    }

    [Fact]
    public async Task Reading_all_leaves_what_came_after_the_one_seen()
    {
        await feed.UseAsync();
        desk.Items = [Item(8), .. desk.Items];

        var answer = await feed.MarkAllAsync(7);

        Assert.True(answer.Succeeded);
        Assert.Equal(1, desk.Asked("read-all 7"));
        Assert.Equal(1, feed.Unread);
        Assert.True(feed.IsUnread(feed.Latest[0]));
        Assert.False(feed.IsUnread(Item(7)));
    }

    /// <summary>
    /// "Tümünü okundu say" marks on the server what the person sees at that moment. A lower one that they see only later (a location
    /// they were given, a row committed late) was not among them: it is unread here too, and can be read.
    /// </summary>
    [Fact]
    public async Task One_that_is_seen_only_after_reading_all_is_unread_and_can_be_marked()
    {
        desk.Items = [Item(7), Item(6)];
        await feed.UseAsync();
        await feed.MarkAllAsync(7);
        Assert.Equal(0, feed.Unread);

        desk.Items = [.. desk.Items, Item(5)];
        await feed.RefreshAsync();
        var late = feed.Latest.Single(i => i.Id == 5);
        Assert.Equal((1, true), (feed.Unread, feed.IsUnread(late)));

        await feed.MarkReadAsync(late);
        Assert.Equal((1, 0), (desk.Asked("read 5"), feed.Unread));
        Assert.All(feed.Latest, i => Assert.False(feed.IsUnread(i)));
    }

    [Fact]
    public async Task Reading_all_that_failed_says_why_and_changes_nothing()
    {
        await feed.UseAsync();
        desk.Fails.Add("read-all");

        var answer = await feed.MarkAllAsync(7);

        Assert.Equal(Lost, answer.ErrorText);
        Assert.Equal(7, feed.Unread);
        Assert.True(feed.IsUnread(feed.Latest[0]));
    }

    [Fact]
    public async Task Sign_out_forgets_the_notifications()
    {
        await feed.UseAsync();
        await feed.MarkAllAsync(7);
        var (reading, marking) = (desk.Gates["list"] = new(), desk.Gates["read-all"] = new());
        var late = feed.RefreshAsync();
        var mark = feed.MarkAllAsync(7);
        var redrawn = 0;
        feed.Changed += () => redrawn++;

        feed.Reset();
        Assert.Equal(1, redrawn);
        reading.SetResult();
        marking.SetResult();
        await Task.WhenAll(late, mark);
        var calls = desk.Calls.Count;
        await feed.RefreshAsync();
        await feed.RefreshIfOlderAsync(TimeSpan.Zero, DateTimeOffset.MaxValue);

        Assert.Equal((false, null, null), (feed.Loaded, feed.Unread, feed.Error));
        Assert.Empty(feed.Latest);
        Assert.Equal(calls, desk.Calls.Count);

        // The next person's own state is not covered by what the one before read.
        Assert.True(feed.IsUnread(Item(7)));
    }

    /// <summary>A bell that knows nothing does not wait for the minute to pass.</summary>
    [Fact]
    public async Task After_a_reading_that_failed_moving_to_another_screen_reads_at_once()
    {
        await feed.UseAsync();
        desk.Fails.Add("summary");
        await feed.RefreshAsync();
        desk.Fails.Clear();

        await feed.RefreshIfOlderAsync(TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow);

        Assert.Equal((3, 7, null), (desk.Asked("summary"), feed.Unread, feed.Error));
        await feed.RefreshIfOlderAsync(TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow);
        Assert.Equal(3, desk.Asked("summary"));
    }

    [Fact]
    public async Task Moving_between_screens_reads_again_only_when_the_last_reading_is_old()
    {
        await feed.UseAsync();

        await feed.RefreshIfOlderAsync(TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow.AddSeconds(30));
        Assert.Equal(1, desk.Asked("summary"));

        await feed.RefreshIfOlderAsync(TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow.AddSeconds(90));
        Assert.Equal(2, desk.Asked("summary"));
    }
}
