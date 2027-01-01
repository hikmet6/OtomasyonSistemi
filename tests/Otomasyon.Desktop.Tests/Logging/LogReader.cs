using System.Text;

namespace Otomasyon.Desktop.Tests.Logging;

/// <summary>Reads the log as an editor does: also while the program writes it.</summary>
internal static class LogReader
{
    public static byte[] Bytes(string file)
    {
        using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[open.Length];
        open.ReadExactly(bytes);
        return bytes;
    }

    public static string Text(string file) => Encoding.UTF8.GetString(Bytes(file));

    /// <summary>The lines that are ended. None when the file is not there yet.</summary>
    public static string[] Lines(string file) => File.Exists(file) ? Text(file).Split("\r\n")[..^1] : [];

    public static async Task<string[]> WaitForAsync(string file, Func<string[], bool> enough)
    {
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            var lines = Lines(file);
            if (enough(lines))
            {
                return lines;
            }

            await Task.Delay(20, late.Token);
        }
    }
}
