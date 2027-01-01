using System.Diagnostics;

using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests.Update;

/// <summary>deploy/masaustu-paket.sh signs with openssl, the program checks with .NET: here one reads what the other wrote.</summary>
public sealed class ScriptSignatureTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("otomasyon-signature-").FullName;

    [Fact]
    public void The_program_takes_what_the_script_signed()
    {
        var feed = Path.Combine(_folder, "releases.win.json");
        File.WriteAllText(feed, """{"Assets":[]}""");

        Sign(TestFile("test-key.pem"), feed);

        var key = FeedKey.FromPem(File.ReadAllText(TestFile("test-key.pub.pem")));
        var signature = File.ReadAllBytes(feed + ".sig");
        Assert.True(key.Signed(File.ReadAllBytes(feed), signature));
        Assert.False(key.Signed("""{"Assets":[{}]}"""u8.ToArray(), signature));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string TestFile(string name) => Path.Combine(Repository.Root, "tests", "Otomasyon.Desktop.Tests", "Update", name);

    private static void Sign(string privateKey, string feed)
    {
        var (code, output) = Run(GitBash(), "-c", ". deploy/lib/masaustu-imza.sh && sign_feed \"$1\" \"$2\"", "sign", privateKey, feed);
        Assert.True(code == 0, output);
    }

    /// <summary>Not the first bash of the path, which may be that of WSL.</summary>
    private static string GitBash()
    {
        var bash = Path.GetFullPath(Path.Combine(Run("git", "--exec-path").Output.Trim(), "..", "..", "..", "bin", "bash.exe"));
        Assert.SkipUnless(File.Exists(bash), "Git Bash, which the scripts of deploy/ run in, was not found.");
        return bash;
    }

    private static (int Code, string Output) Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = Repository.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        })!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + errors.Result);
    }
}
