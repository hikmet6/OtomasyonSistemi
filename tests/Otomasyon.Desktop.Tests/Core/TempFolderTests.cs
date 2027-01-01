namespace Otomasyon.Desktop.Tests.Core;

public sealed class TempFolderTests
{
    /// <summary>A virus scanner puts a file of its own beside one of ours for a moment. Here it does so without a pause, and many times, as it takes some luck to come in between.</summary>
    [Fact]
    public void It_is_gone_also_when_somebody_puts_files_in_it_meanwhile()
    {
        for (var turn = 0; turn < 20; turn++)
        {
            var folder = new TempFolder();
            var somebody = new Thread(() =>
            {
                for (var i = 0; Directory.Exists(folder.Path); i++)
                {
                    try
                    {
                        new FileStream(Path.Combine(folder.Path, $"{i}.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.Delete, 1, FileOptions.DeleteOnClose).Dispose();
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        // Deleted while somebody still had it.
                    }
                }
            })
            { IsBackground = true };
            somebody.Start();

            folder.Dispose();

            Assert.False(Directory.Exists(folder.Path));
            somebody.Join();
        }
    }
}
