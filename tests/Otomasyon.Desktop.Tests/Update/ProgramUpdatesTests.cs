using System.Collections.Concurrent;

using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests.Update;

/// <summary>What the program does with what its server offers (ADR 0035), against a server on this computer.</summary>
public sealed class ProgramUpdatesTests : IDisposable
{
    private readonly UpdateTrial _trial = new();

    public void Dispose() => _trial.Dispose();

    /// <summary>After a way back of the server its version is an older one; the program goes back with it.</summary>
    [Theory]
    [InlineData(UpdateTrial.Newer)]
    [InlineData(UpdateTrial.Older)]
    public async Task Another_version_on_the_server_is_fetched_and_ready(string version)
    {
        var package = _trial.Offer(version);
        var program = _trial.Start();
        var seen = new ConcurrentQueue<UpdateStatus>();
        program.Changed += () => seen.Enqueue(program.Status);

        await program.CheckAsync();

        Assert.Equal(new UpdateStatus(UpdateState.Ready, version), program.Status);
        Assert.Equal(version, program.ReadyVersion);
        Assert.Equal(package, File.ReadAllBytes(_trial.Stored(version)));
        Assert.Equal(DateTimeOffset.Now, program.LastChecked!.Value, TimeSpan.FromMinutes(1));
        var percents = seen.Where(status => status.State == UpdateState.Downloading).Select(status => status.Percent).ToList();
        Assert.Equal(0, percents[0]);
        Assert.Equal(100, percents[^1]);
        Assert.Equal(percents.Order(), percents);
    }

    [Fact]
    public async Task The_servers_version_running_here_is_left_as_it_is()
    {
        _trial.Offer(UpdateTrial.Installed);
        var program = _trial.Start();

        await program.CheckAsync();

        Assert.Equal(UpdateState.UpToDate, program.Status.State);
        Assert.Null(program.ReadyVersion);
        Assert.NotNull(program.LastChecked);
        Assert.Equal(["releases.win.json", "releases.win.json.sig"], _trial.Server.Requests);
    }

    /// <summary>Started by a developer or out of an unpacked folder, or built before the owner made the key.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_copy_that_cannot_be_updated_says_so_and_asks_nobody(bool installed)
    {
        _trial.Offer(UpdateTrial.Newer);
        using var program = new ProgramUpdates(
            _trial.Server.Address, installed ? null : _trial.Key, _trial.LocatorFor(installed ? UpdateTrial.Installed : null), _trial.Log);

        await program.CheckAsync();

        Assert.Equal(UpdateState.NeverUpdates, program.Status.State);
        Assert.False(program.TryRestart([]));
        Assert.Empty(_trial.Server.Requests);
    }

    [Fact]
    public async Task A_server_without_a_package_offers_nothing()
    {
        var program = _trial.Start();

        await program.CheckAsync();

        Assert.Equal(UpdateState.NothingOffered, program.Status.State);
    }

    /// <summary>Somebody who took over the server, or a fault on the way: nothing of it reaches this computer's folder, and the log has the reason.</summary>
    [Theory]
    [InlineData(nameof(UpdateState.NoSignature))]
    [InlineData(nameof(UpdateState.WrongSignature))]
    [InlineData(nameof(UpdateState.NoChecksum))]
    [InlineData(nameof(UpdateState.ForeignAddress))]
    [InlineData(nameof(UpdateState.DamagedPackage))]
    public async Task What_is_refused_is_said_and_logged_and_not_kept(string reason)
    {
        var refusal = Enum.Parse<UpdateState>(reason);
        _trial.Offer(
            UpdateTrial.Newer,
            name: refusal == UpdateState.ForeignAddress ? "https://baska.example/OtomasyonDeneme-2027.101.903-full.nupkg" : null,
            sha256: refusal == UpdateState.NoChecksum ? "" : null);
        switch (refusal)
        {
            case UpdateState.NoSignature:
                _trial.Server.Files.Remove("releases.win.json.sig", out _);
                break;
            case UpdateState.WrongSignature:
                _trial.Server.Files["releases.win.json"][^1] ^= 1;
                break;
            case UpdateState.DamagedPackage:
                _trial.Server.Files[UpdateTrial.NameOf(UpdateTrial.Newer)][1000] ^= 1;
                break;
        }

        var program = _trial.Start();
        await program.CheckAsync();

        Assert.Equal(refusal, program.Status.State);
        Assert.Null(program.ReadyVersion);
        Assert.False(program.RestartsByItself(workspaceOpen: false, passwordBeingTyped: false));
        Assert.Empty(Directory.GetFiles(_trial.Packages, "*.nupkg*"));
        Assert.Contains($"Warning: No update: {refusal}.", _trial.Log.Lines);
    }

    [Fact]
    public async Task A_server_that_is_away_is_asked_again_at_the_next_check()
    {
        _trial.Offer(UpdateTrial.Newer);
        var answers = false;
        _trial.Server.Before = (_, _) => Task.FromResult(!answers);
        var program = _trial.Start();

        await program.CheckAsync();
        Assert.Equal(UpdateState.NotReached, program.Status.State);

        answers = true;
        await program.CheckAsync();
        Assert.Equal(UpdateState.Ready, program.Status.State);
    }

    [Fact]
    public async Task A_download_that_breaks_off_leaves_nothing_and_starts_again_at_the_next_check()
    {
        var package = _trial.Offer(UpdateTrial.Newer);
        var breaks = true;
        _trial.Server.Before = async (name, answer) =>
        {
            if (!breaks || name != UpdateTrial.NameOf(UpdateTrial.Newer))
            {
                return false;
            }

            await FeedServer.WriteHeadAsync(answer, "200 OK", $"Content-Length: {package.Length}");
            await answer.WriteAsync(package.AsMemory(0, package.Length / 2));
            return true;
        };
        var program = _trial.Start();

        await program.CheckAsync();
        Assert.Equal(UpdateState.NotReached, program.Status.State);
        Assert.Empty(Directory.GetFiles(_trial.Packages, "*.nupkg*"));

        breaks = false;
        await program.CheckAsync();
        Assert.Equal(package, File.ReadAllBytes(_trial.Stored(UpdateTrial.Newer)));
    }

    /// <summary>A package bigger than what is free on the disk, which Windows refuses by itself.</summary>
    [Fact]
    public async Task Without_room_on_the_disk_nothing_is_fetched()
    {
        var free = new DriveInfo(Path.GetPathRoot(_trial.Packages)!).AvailableFreeSpace;
        _trial.Offer(UpdateTrial.Newer, size: free + (1L << 30));
        var program = _trial.Start();

        await program.CheckAsync();

        Assert.Equal(UpdateState.NoRoomOnDisk, program.Status.State);
        Assert.Empty(Directory.GetFiles(_trial.Packages, "*.nupkg*"));
    }

    [Fact]
    public async Task A_folder_that_takes_no_file_is_a_failure_of_this_computer()
    {
        _trial.Offer(UpdateTrial.Newer);
        Directory.CreateDirectory(_trial.Stored(UpdateTrial.Newer) + ".partial");
        var program = _trial.Start();

        await program.CheckAsync();

        Assert.Equal(UpdateState.Failed, program.Status.State);
    }

    [Fact]
    public async Task A_version_that_is_ready_stays_ready_while_the_server_is_away_or_refused()
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        await program.CheckAsync();

        _trial.Server.Files["releases.win.json"][^1] ^= 1;
        await program.CheckAsync();

        Assert.Equal(UpdateState.WrongSignature, program.Status.State);
        Assert.Equal(UpdateTrial.Newer, program.ReadyVersion);
        Assert.True(program.RestartsByItself(workspaceOpen: false, passwordBeingTyped: false));
    }

    [Fact]
    public async Task A_version_that_is_ready_is_fetched_only_once()
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        await program.CheckAsync();
        await program.CheckAsync();

        Assert.Equal(new UpdateStatus(UpdateState.Ready, UpdateTrial.Newer), program.Status);
        Assert.Single(_trial.Server.Requests, UpdateTrial.NameOf(UpdateTrial.Newer));
    }

    /// <summary>The newer version is ready when the server goes back to the one that runs here: the restart would leave the server's version.</summary>
    [Fact]
    public async Task A_version_the_server_took_back_is_no_longer_ready()
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        await program.CheckAsync();

        _trial.Offer(UpdateTrial.Installed);
        await program.CheckAsync();

        Assert.Equal(UpdateState.UpToDate, program.Status.State);
        Assert.Null(program.ReadyVersion);
        Assert.False(program.TryRestart([]));
    }

    [Fact]
    public async Task The_next_version_takes_the_place_of_the_one_that_was_ready()
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        await program.CheckAsync();

        _trial.Offer(UpdateTrial.Older);
        await program.CheckAsync();

        Assert.Equal(UpdateTrial.Older, program.ReadyVersion);
        Assert.Equal([_trial.Stored(UpdateTrial.Older)], Directory.GetFiles(_trial.Packages, "*.nupkg*"));
    }

    [Fact]
    public async Task A_package_fetched_before_the_program_ended_is_used_at_the_next_start()
    {
        _trial.Offer(UpdateTrial.Newer);
        await _trial.Start().CheckAsync();
        var program = _trial.Start();

        await program.CheckAsync();

        Assert.Equal(UpdateTrial.Newer, program.ReadyVersion);
        Assert.Single(_trial.Server.Requests, UpdateTrial.NameOf(UpdateTrial.Newer));
    }

    /// <summary>A power cut can leave a file with the right name and not all of its content.</summary>
    [Fact]
    public async Task A_package_damaged_since_it_was_fetched_is_fetched_again()
    {
        var package = _trial.Offer(UpdateTrial.Newer);
        await _trial.Start().CheckAsync();
        var damaged = package.ToArray();
        Array.Clear(damaged, damaged.Length / 2, damaged.Length / 2);
        File.WriteAllBytes(_trial.Stored(UpdateTrial.Newer), damaged);
        var program = _trial.Start();

        await program.CheckAsync();

        Assert.Equal(UpdateTrial.Newer, program.ReadyVersion);
        Assert.Equal(package, File.ReadAllBytes(_trial.Stored(UpdateTrial.Newer)));
    }

    [Fact]
    public async Task Two_checks_at_once_are_one()
    {
        _trial.Offer(UpdateTrial.Newer);
        var held = new TaskCompletionSource();
        _trial.Server.Before = async (_, _) =>
        {
            await held.Task;
            return false;
        };
        var program = _trial.Start();

        var first = program.CheckAsync();
        var second = program.CheckAsync();
        held.SetResult();
        await second;

        Assert.Same(first, second);
        Assert.Equal(3, _trial.Server.Requests.Count);
    }

    /// <summary>Never over somebody's work.</summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public async Task It_restarts_by_itself_only_while_nobody_works(bool workspaceOpen, bool passwordBeingTyped, bool restarts)
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        Assert.False(program.RestartsByItself(workspaceOpen, passwordBeingTyped));

        await program.CheckAsync();

        Assert.Equal(restarts, program.RestartsByItself(workspaceOpen, passwordBeingTyped));
    }

    [Fact]
    public async Task A_restart_hands_the_package_and_the_arguments_to_the_updater()
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        Assert.False(program.TryRestart([]));
        await program.CheckAsync();

        Assert.True(program.TryRestart(["--veri", @"D:\Bir klasör"]));

        var started = Assert.Single(_trial.Started);
        Assert.Equal(
            [
                _trial.Updater, "apply", "--package", _trial.Stored(UpdateTrial.Newer), "--waitPid", $"{Environment.ProcessId}",
                "--rootDir", Path.GetDirectoryName(_trial.Updater)!, "--packageDir", _trial.Packages, "--", "--veri", @"D:\Bir klasör",
            ],
            started);
    }

    /// <summary>The program takes a moment to end. Another version that came meanwhile would throw away the package the updater waits with.</summary>
    [Fact]
    public async Task A_check_that_has_just_begun_ends_with_the_restart_and_leaves_the_package_to_the_updater()
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        await program.CheckAsync();
        _trial.Offer(UpdateTrial.Older);
        var (asked, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        _trial.Server.Before = async (_, _) =>
        {
            asked.TrySetResult();
            await answer.Task;
            return false;
        };
        var check = program.CheckAsync();
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.True(program.TryRestart([]));
        answer.SetResult();
        await check;
        await program.CheckAsync();

        Assert.True(File.Exists(_trial.Stored(UpdateTrial.Newer)));
        Assert.Equal(["releases.win.json", "releases.win.json.sig", UpdateTrial.NameOf(UpdateTrial.Newer), "releases.win.json"], _trial.Server.Requests);
    }

    /// <summary>It may have been ready for days, and the program would end itself for a package the updater can do nothing with.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_package_that_was_exchanged_or_deleted_since_is_not_handed_over_and_is_fetched_again(bool deleted)
    {
        var package = _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        await program.CheckAsync();
        if (deleted)
        {
            File.Delete(_trial.Stored(UpdateTrial.Newer));
        }
        else
        {
            File.WriteAllText(_trial.Stored(UpdateTrial.Newer), "another program");
        }

        Assert.False(program.TryRestart([]));
        Assert.Equal(UpdateState.DamagedPackage, program.Status.State);
        Assert.Null(program.ReadyVersion);
        Assert.Empty(_trial.Started);

        await program.CheckAsync();
        Assert.Equal(package, File.ReadAllBytes(_trial.Stored(UpdateTrial.Newer)));
        Assert.True(program.RestartsByItself(workspaceOpen: false, passwordBeingTyped: false));
        Assert.True(program.TryRestart([]));
    }

    /// <summary>
    /// The updater starts the old program again when it could not put the new version in place, and an updater that is itself damaged starts nothing.
    /// Without this the program would restart as soon as somebody starts it, every time.
    /// </summary>
    [Fact]
    public async Task A_version_that_did_not_come_into_place_waits_for_the_person_and_is_fetched_anew_with_its_updater()
    {
        _trial.Offer(UpdateTrial.Newer);
        var before = _trial.Start();
        await before.CheckAsync();
        Assert.True(before.TryRestart([]));
        File.WriteAllText(_trial.Updater, "damaged");

        var after = _trial.Start();
        await after.CheckAsync();

        Assert.Equal(UpdateTrial.Newer, after.ReadyVersion);
        Assert.False(after.RestartsByItself(workspaceOpen: false, passwordBeingTyped: false));
        Assert.Equal(UpdateTrial.UpdaterOf(UpdateTrial.Newer), File.ReadAllText(_trial.Updater));
        Assert.Equal(2, _trial.Server.Requests.Count(name => name == UpdateTrial.NameOf(UpdateTrial.Newer)));
        Assert.True(after.TryRestart([]));
    }

    [Fact]
    public async Task Another_version_after_one_that_did_not_come_into_place_has_its_own_try()
    {
        _trial.Offer(UpdateTrial.Newer);
        var before = _trial.Start();
        await before.CheckAsync();
        Assert.True(before.TryRestart([]));

        _trial.Offer(UpdateTrial.Older);
        var after = _trial.Start();
        await after.CheckAsync();

        Assert.True(after.RestartsByItself(workspaceOpen: false, passwordBeingTyped: false));
    }

    /// <summary>There, back and there again: the second time is not a try in vain.</summary>
    [Fact]
    public async Task A_version_that_came_into_place_can_come_again()
    {
        _trial.Offer(UpdateTrial.Newer);
        var before = _trial.Start();
        await before.CheckAsync();
        Assert.True(before.TryRestart([]));
        await _trial.Start(installed: UpdateTrial.Newer).CheckAsync();

        var back = _trial.Start();
        await back.CheckAsync();

        Assert.True(back.RestartsByItself(workspaceOpen: false, passwordBeingTyped: false));
    }

    [Fact]
    public async Task An_updater_that_cannot_be_started_leaves_the_program_running()
    {
        _trial.Offer(UpdateTrial.Newer);
        var program = _trial.Start();
        await program.CheckAsync();
        File.Delete(_trial.Updater);

        Assert.False(program.TryRestart([]));
        Assert.Equal(UpdateState.Failed, program.Status.State);

        await program.CheckAsync();
        Assert.Equal(UpdateTrial.Newer, program.ReadyVersion);
        Assert.True(program.TryRestart([]));
    }
}
