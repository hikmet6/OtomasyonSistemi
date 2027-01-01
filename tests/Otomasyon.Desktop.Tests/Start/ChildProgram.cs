using System.Diagnostics;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>
/// A program of its own for the rules that only show when one dies: this test program once more, which plays one method and never comes to its tests. That must
/// not be a test itself, as the runner would catch the error a program is to die of.
/// </summary>
internal sealed class ChildProgram : IDisposable
{
    private const string PlayVariable = "OTOMASYON_TEST_PLAY";
    private const string FolderVariable = "OTOMASYON_TEST_FOLDER";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string folder;
    private readonly Process process;

    /// <param name="play">A static method, the whole program.</param>
    /// <param name="folder">Where both leave word for each other.</param>
    public ChildProgram(Action play, string folder)
    {
        this.folder = folder;
        process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            CreateNoWindow = true,
            Environment =
            {
                ["DOTNET_STARTUP_HOOKS"] = typeof(StartupHook).Assembly.Location,
                [PlayVariable] = $"{play.Method.DeclaringType!.FullName} {play.Method.Name}",
                [FolderVariable] = folder,
            },
        })!;
    }

    /// <summary>In the child: the folder it was given.</summary>
    public static string Folder => Environment.GetEnvironmentVariable(FolderVariable)!;

    /// <summary>In the child: plays what it was started for.</summary>
    public static void Play()
    {
        var names = Environment.GetEnvironmentVariable(PlayVariable)!.Split(' ');
        typeof(ChildProgram).Assembly.GetType(names[0], throwOnError: true)!.GetMethod(names[1])!.CreateDelegate<Action>()();
    }

    /// <summary>In the child: leaves word.</summary>
    public static void Say(string word) => File.WriteAllText(Path.Combine(Folder, word), "");

    /// <summary>In the child: goes on until it is killed; should nobody do it, it does not stay for ever.</summary>
    public static void StayUntilKilled() => Thread.Sleep(Patience);

    public async Task HearAsync(string word)
    {
        using var late = new CancellationTokenSource(Patience);
        while (!File.Exists(Path.Combine(folder, word)))
        {
            await Task.Delay(20, late.Token);
        }
    }

    /// <summary>As the Task Manager does it: the child gets no chance to tidy up.</summary>
    public Task KillAsync()
    {
        process.Kill();
        return EndAsync();
    }

    public async Task EndAsync()
    {
        using var late = new CancellationTokenSource(Patience);
        await process.WaitForExitAsync(late.Token);
    }

    public void Dispose()
    {
        process.Kill();
        process.WaitForExit(); // It holds its files until it is really gone.
        process.Dispose();
    }
}
