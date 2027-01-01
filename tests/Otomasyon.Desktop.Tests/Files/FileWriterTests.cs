using System.Security.AccessControl;
using System.Security.Principal;
using Otomasyon.Desktop.Files;

namespace Otomasyon.Desktop.Tests.Files;

/// <summary>A file is written whole or not at all, and what Windows refuses has words.</summary>
public sealed class FileWriterTests : IDisposable
{
    private static readonly byte[] New = [1, 2, 3, 4];
    private readonly TempFolder folder = new();

    private string Target => folder.Of("liste.xlsx");

    public void Dispose() => folder.Dispose();

    [Fact]
    public void It_is_written_byte_by_byte_and_takes_the_place_of_the_one_before()
    {
        Assert.Null(FileWriter.Write(Target, New));
        Assert.Equal(New, File.ReadAllBytes(Target));

        Assert.Null(FileWriter.Write(Target, [9]));
        Assert.Equal([9], File.ReadAllBytes(Target));
        Assert.Equal(["liste.xlsx"], folder.Files());
    }

    /// <summary>As Excel holds it: others may read it. And as somebody who lets nobody near it, or lets it even be deleted.</summary>
    [Theory]
    [InlineData(FileShare.Read)]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.ReadWrite | FileShare.Delete)]
    public void One_that_is_open_elsewhere_stays_what_it_was(FileShare share)
    {
        File.WriteAllText(Target, "eski");
        using (new FileStream(Target, FileMode.Open, FileAccess.Read, share))
        {
            Refused("Dosya başka bir programda açık. Orada kapatıp yeniden deneyin.");
        }

        Assert.Equal("eski", File.ReadAllText(Target));
    }

    [Fact]
    public void One_that_may_not_be_written_stays_what_it_was()
    {
        File.WriteAllText(Target, "eski");
        File.SetAttributes(Target, FileAttributes.ReadOnly);

        Refused("Windows bu dosyayı o klasöre yazmaya izin vermiyor. Başka bir klasör seçin.");

        File.SetAttributes(Target, FileAttributes.Normal);
        Assert.Equal("eski", File.ReadAllText(Target));
    }

    [Fact]
    public void A_folder_that_takes_no_file_gets_none()
    {
        var closed = new DirectoryInfo(folder.Of()).CreateSubdirectory("kapali");
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var rights = closed.GetAccessControl();
        rights.AddAccessRule(rule);
        closed.SetAccessControl(rights);

        Refused("Windows bu dosyayı o klasöre yazmaya izin vermiyor. Başka bir klasör seçin.", "kapali", "liste.xlsx");

        rights.RemoveAccessRule(rule);
        closed.SetAccessControl(rights);
        Assert.Empty(folder.Files("kapali"));
    }

    [Fact]
    public void A_place_that_is_gone_is_said() =>
        Refused("Seçtiğiniz yere ulaşılamıyor. Bağlı olduğunu kontrol edin ya da başka bir yer seçin.", "yok", "liste.xlsx");

    /// <summary>A full disk cannot be made here; these are the numbers Windows gives.</summary>
    [Theory]
    [InlineData(32, "Dosya başka bir programda açık. Orada kapatıp yeniden deneyin.")]
    [InlineData(33, "Dosya başka bir programda açık. Orada kapatıp yeniden deneyin.")]
    [InlineData(5, "Windows bu dosyayı o klasöre yazmaya izin vermiyor. Başka bir klasör seçin.")]
    [InlineData(19, "Windows bu dosyayı o klasöre yazmaya izin vermiyor. Başka bir klasör seçin.")]
    [InlineData(39, "Diskte yer kalmadı. Yer açın ya da başka bir yer seçin.")]
    [InlineData(112, "Diskte yer kalmadı. Yer açın ya da başka bir yer seçin.")]
    [InlineData(1295, "Diskte yer kalmadı. Yer açın ya da başka bir yer seçin.")]
    [InlineData(21, "Seçtiğiniz yere ulaşılamıyor. Bağlı olduğunu kontrol edin ya da başka bir yer seçin.")]
    public void Each_refusal_has_its_words(int error, string words) =>
        Assert.Equal("Kaydedilemedi: liste.xlsx. " + words, FileTexts.NotSaved("liste.xlsx", new IOException("", unchecked((int)0x80070000) | error)));

    private void Refused(string words, params string[] place)
    {
        place = place.Length == 0 ? ["liste.xlsx"] : place;
        var refused = FileWriter.Write(folder.Of(place), New);

        Assert.NotNull(refused);
        Assert.Equal("Kaydedilemedi: liste.xlsx. " + words, FileTexts.NotSaved("liste.xlsx", refused));
        // Nothing half written lies beside it.
        Assert.DoesNotContain(Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories), file => Path.GetFileName(file) != "liste.xlsx");
    }
}
