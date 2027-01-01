namespace Otomasyon.Desktop.Tests;

public sealed class TemporaryFolderTests
{
    [Fact]
    public async Task A_folder_goes_as_soon_as_another_program_has_let_go_of_its_file()
    {
        var folder = Directory.CreateTempSubdirectory("otomasyon-folder-").FullName;
        var held = new FileStream(Path.Combine(folder, "held"), FileMode.Create, FileAccess.Write, FileShare.None);
        var letGo = Task.Run(() =>
        {
            Thread.Sleep(300);
            held.Dispose();
        }, TestContext.Current.CancellationToken);

        TemporaryFolder.Delete(folder);
        await letGo;

        Assert.False(Directory.Exists(folder));
    }
}
