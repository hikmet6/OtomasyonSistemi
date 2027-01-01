using System.Diagnostics;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>
/// A folder of one test, gone with everything in it when the test ends. A virus scanner may put a file of its own beside one of ours for a moment, under the same
/// name in capitals with ".tmp" behind it: that one is not counted, and waited for at the end.
/// </summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("otomasyon-masaustu-").FullName;

    public string Of(params string[] names) => System.IO.Path.Combine([Path, .. names]);

    /// <summary>The names of our files in it, or in a folder in it, in their order.</summary>
    public string[] Files(params string[] names) =>
    [
        .. Directory.GetFiles(Of(names))
            .Select(file => System.IO.Path.GetFileName(file))
            .Where(name => !name.EndsWith(".tmp", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal),
    ];

    public void Dispose()
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (IOException) when (clock.Elapsed < TimeSpan.FromSeconds(5))
            {
                Thread.Sleep(20);
            }
        }
    }
}
