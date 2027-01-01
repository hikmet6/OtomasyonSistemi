using System.Diagnostics;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>
/// A program of its own for the rules that only show when one dies: this test program once more, told to run one test that is marked explicit and plays it.
/// </summary>
internal sealed class ChildProgram : IDisposable
{
    private const string FolderVariable = "OTOMASYON_TEST_FOLDER";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string folder;
    private readonly Process process;

    /// <param name="playedBy">The class with the explicit test.</param>
    /// <param name="method">Its name.</param>
    /// <param name="folder">Where both leave word for each other.</param>
    public ChildProgram(Type playedBy, string method, string folder)
    {
        this.folder = folder;
        process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            CreateNoWindow = true,
            ArgumentList = { "-explicit", "only", "-method", $"{playedBy.FullName}.{method}" },
            Environment = { [FolderVariable] = folder },
        })!;
    }

    /// <summary>In the child: the folder it was given. None: it was not started from here, and the explicit test has nothing to play.</summary>
    public static string? Folder => Environment.GetEnvironmentVariable(FolderVariable);

    /// <summary>In the child: leaves word.</summary>
    public static void Say(string word) => File.WriteAllText(Path.Combine(Folder!, word), "");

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
        process.Dispose();
    }
}
