using System.Diagnostics;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>A second name for a folder. Unlike a symbolic link it asks for no right of its own; .NET can follow one but not make one.</summary>
internal sealed class Junction : IDisposable
{
    private readonly string name;

    public Junction(string name, string folder)
    {
        this.name = name;
        using var command = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{name}\" \"{folder}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        command.StandardOutput.ReadToEnd();
        command.WaitForExit();
        Assert.Equal(0, command.ExitCode);
    }

    /// <summary>The name alone goes, and before the folder above it: deleting that with all in it stumbles over a junction.</summary>
    public void Dispose() => Directory.Delete(name);
}
