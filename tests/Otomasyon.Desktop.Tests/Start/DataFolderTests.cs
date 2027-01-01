using System.Security.AccessControl;
using System.Security.Principal;
using Otomasyon.Desktop.Start;

namespace Otomasyon.Desktop.Tests.Start;

public sealed class DataFolderTests
{
    [Fact]
    public void Without_a_folder_named_it_is_the_one_of_this_Windows_user()
    {
        var folder = new DataFolder();

        Assert.Equal(Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Otomasyon", "Masaustu"), folder.Root);
    }

    [Fact]
    public void Everything_it_names_lies_in_it()
    {
        var folder = new DataFolder(@"C:\Deneme");

        Assert.Equal(
            [@"C:\Deneme\Gunluk", @"C:\Deneme\WebView2", @"C:\Deneme\cihaz.bin", @"C:\Deneme\pencere.json"],
            [folder.Log, folder.WebView, folder.DeviceToken, folder.WindowPlacement]);
    }

    [Fact]
    public void It_is_made_with_the_folders_above_it_and_left_empty()
    {
        using var temp = new TempFolder();
        var folder = new DataFolder(temp.Of("Otomasyon", "Masaustu"));

        Assert.Null(folder.Prepare());

        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Root));
    }

    [Fact]
    public void What_is_in_it_stays()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.Of("ayarlar.json"), "{}");

        Assert.Null(new DataFolder(temp.Path).Prepare());

        Assert.Equal([temp.Of("ayarlar.json")], Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void Without_the_right_to_write_it_says_so()
    {
        using var temp = new TempFolder();
        var directory = new DirectoryInfo(temp.Path);
        var refused = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var access = directory.GetAccessControl();
        access.AddAccessRule(refused);
        directory.SetAccessControl(access);
        try
        {
            Assert.Equal(DataFolderProblem.NoRight, new DataFolder(temp.Path).Prepare());
        }
        finally
        {
            access.RemoveAccessRule(refused);
            directory.SetAccessControl(access);
        }
    }

    [Fact]
    public void On_a_drive_that_is_not_there_it_says_so()
    {
        var used = DriveInfo.GetDrives().Select(drive => drive.Name[0]).ToHashSet();
        var free = Enumerable.Range('D', 'Z' - 'D' + 1).Select(letter => (char)letter).Last(letter => !used.Contains(letter));

        Assert.Equal(DataFolderProblem.NotThere, new DataFolder($@"{free}:\Otomasyon").Prepare());
    }

    [Theory]
    [InlineData("dosya")]
    [InlineData(@"dosya\Masaustu")]
    public void Where_a_file_stands_in_its_way_there_is_no_folder(string name)
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.Of("dosya"), "");

        Assert.Equal(DataFolderProblem.NotThere, new DataFolder(temp.Of(name)).Prepare());
    }

    /// <summary>A disk cannot be filled up for a test, so this one stops at the numbers Windows gives.</summary>
    [Theory]
    [InlineData(0x80070070)] // ERROR_DISK_FULL
    [InlineData(0x80070027)] // ERROR_HANDLE_DISK_FULL
    [InlineData(0x8007050F)] // ERROR_DISK_QUOTA_EXCEEDED
    public void A_full_disk_has_a_word_of_its_own(uint number) =>
        Assert.Equal(DataFolderProblem.DiskFull, DataFolder.ProblemOf(new IOException("dolu", unchecked((int)number))));
}
