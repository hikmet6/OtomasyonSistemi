using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests.Update;

/// <summary>Which server is asked, and what is known of the answers. What the window makes of it: MainWindowUpdatesTests.</summary>
public sealed class UpdateWatchTests
{
    private static readonly Uri Other = new("https://baska-sunucu.ornek/");

    [Fact]
    public Task Before_there_is_a_server_it_asks_nobody_and_then_it_does() => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        trial.Offer(UpdateTrial.Installed);
        stage.Trial = trial;
        var server = stage.Core.Settings.Server;
        stage.Core.Settings.Server = null;
        stage.Updates.Begin();
        Assert.Equal((UpdateState.NotChecked, false), (stage.Updates.Status.State, stage.Updates.IsChecking));

        stage.Core.Settings.Server = server;
        stage.Updates.Check();

        await ProgramStage.UntilAsync(() => stage.Updates.Status.State == UpdateState.UpToDate, "the answer");
    });

    /// <summary>In the middle of a download from the one before, which would otherwise write into the same folder.</summary>
    [Fact]
    public Task Another_server_has_the_say_from_now_on() => ProgramStage.RunAsync(async stage =>
    {
        using var first = new UpdateTrial();
        using var second = new UpdateTrial();
        var package = first.Offer(UpdateTrial.Newer);
        second.Offer(UpdateTrial.Older);
        var isHalf = false;
        var never = new TaskCompletionSource<bool>();
        first.Server.Before = async (name, answer) =>
        {
            if (name != UpdateTrial.NameOf(UpdateTrial.Newer))
            {
                return false;
            }

            await FeedServer.WriteHeadAsync(answer, "200 OK", $"Content-Length: {package.Length}");
            await answer.WriteAsync(package.AsMemory(0, package.Length / 2));
            isHalf = true;
            return await never.Task;
        };
        stage.Trial = first;
        stage.Updates.Begin();
        await ProgramStage.UntilAsync(() => isHalf, "half of the package");

        stage.Trial = second;
        stage.Core.Settings.Server = Other;
        stage.Updates.Check();

        // Far less than the half minute a silent server has.
        await ProgramStage.UntilAsync(() => stage.Updates.ReadyVersion is not null, "the other version");
        Assert.Equal(UpdateTrial.Older, stage.Updates.Status.Version);
        Assert.False(stage.Updates.IsChecking);
        Assert.Empty(first.Log.Lines);
        Assert.Empty(Directory.GetFiles(first.Packages, "*.nupkg"));
        never.SetResult(true);
    });

    /// <summary>On the computer both have one folder, and Velopack clears it after a download. What is still at work there is waited for.</summary>
    [Fact]
    public Task The_next_server_is_asked_only_when_the_check_of_the_one_before_has_ended() => ProgramStage.RunAsync(async stage =>
    {
        using var first = new UpdateTrial();
        using var second = new UpdateTrial();
        first.Offer(UpdateTrial.Newer);
        second.Offer(UpdateTrial.Older);
        using var goesOn = new ManualResetEventSlim();
        stage.Trial = first;
        stage.Updates.Begin();
        // The check is held in its own thread, where it says that the download begins.
        var isHeld = false;
        Assert.Single(first.Programs).Changed += () =>
        {
            isHeld = true;
            goesOn.Wait(TimeSpan.FromSeconds(20));
        };
        await ProgramStage.UntilAsync(() => isHeld, "the download");

        stage.Trial = second;
        stage.Core.Settings.Server = Other;
        stage.Updates.Check();
        await Task.Delay(200);
        Assert.Empty(second.Server.Requests);

        goesOn.Set();
        await ProgramStage.UntilAsync(() => stage.Updates.ReadyVersion == UpdateTrial.Older, "the other version");
    });

    [Fact]
    public Task What_the_server_before_had_ready_counts_for_nothing() => ProgramStage.RunAsync(async stage =>
    {
        using var first = new UpdateTrial();
        using var second = new UpdateTrial();
        first.Offer(UpdateTrial.Newer);
        stage.Trial = first;
        stage.Updates.Begin();
        await ProgramStage.UntilAsync(() => stage.Updates.ReadyVersion is not null, "the version");

        stage.Trial = second;
        stage.Core.Settings.Server = Other;
        stage.Updates.Check();

        Assert.Null(stage.Updates.ReadyVersion);
        Assert.False(stage.Updates.TryRestart(staysBehind: false));
        await ProgramStage.UntilAsync(() => stage.Updates.Status.State == UpdateState.NothingOffered, "the answer");
    });

    [Fact]
    public Task At_the_end_of_the_program_nothing_is_told_any_more() => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        var isAsked = false;
        var never = new TaskCompletionSource<bool>();
        trial.Server.Before = (_, _) =>
        {
            isAsked = true;
            return never.Task;
        };
        stage.Trial = trial;
        var updates = stage.Updates;
        updates.Begin();
        await ProgramStage.UntilAsync(() => isAsked, "the question");
        var told = 0;
        updates.Changed += () => told++;

        updates.Dispose();
        stage.Clock.Advance(UpdateWatch.Interval);
        await Task.Delay(100);

        Assert.Equal(0, told);
        Assert.Empty(trial.Log.Lines);
        never.SetResult(true);
    });
}
