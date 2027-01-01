namespace Otomasyon.Desktop.Tests;

/// <summary>Folders the tests make among the computer's temporary files, and leave nothing of.</summary>
internal static class TemporaryFolder
{
    /// <summary>
    /// Deletes the folder until it is gone. Now and then another program of the computer has a file of it open for a moment: the delete then throws, or
    /// says nothing and leaves the folder there.
    /// </summary>
    public static void Delete(string folder)
    {
        for (var tries = 1; Directory.Exists(folder); tries++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && tries < 50)
            {
            }

            if (Directory.Exists(folder))
            {
                Assert.True(tries < 50, $"{folder} is still there.");
                Thread.Sleep(100);
            }
        }
    }
}
