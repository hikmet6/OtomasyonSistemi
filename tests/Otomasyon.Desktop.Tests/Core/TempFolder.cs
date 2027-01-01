using System.Diagnostics;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>A folder of its own for one test, gone with it.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("otomasyon-test-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Delete(Path);

    /// <summary>
    /// Deletes a folder of a test with everything in it, and comes back when it is gone: nothing of the tests is to stay in the temp folder of whoever runs them.
    /// A virus scanner may hold a file of ours for a moment, or put one of its own beside it: .NET then throws, or says nothing and leaves the folder there.
    /// </summary>
    public static void Delete(string path)
    {
        for (var clock = Stopwatch.StartNew(); ; Thread.Sleep(20))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Tried again, if it is still there.
            }

            if (!Directory.Exists(path))
            {
                return;
            }

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"The folder of a test does not go: {path}");
        }
    }
}
