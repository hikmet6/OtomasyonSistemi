namespace Otomasyon.Desktop.Tests;

public sealed class TempFolderTests
{
    /// <summary>As a virus scanner does it, only without a pause. Twenty times, as it takes some luck to come in between.</summary>
    [Fact]
    public void It_is_gone_also_when_somebody_puts_files_in_it_meanwhile()
    {
        for (var turn = 0; turn < 20; turn++)
        {
            var folder = new TempFolder();
            File.WriteAllText(folder.Of("ayarlar.json"), "{}");
            var somebody = new Thread(() =>
            {
                for (var i = 0; Directory.Exists(folder.Path); i++)
                {
                    try
                    {
                        new FileStream(folder.Of($"AYARLAR.JSON{i}.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.Delete, 1, FileOptions.DeleteOnClose).Dispose();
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
