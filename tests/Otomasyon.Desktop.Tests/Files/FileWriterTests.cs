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
        using (Forbidden(FileSystemRights.CreateFiles))
        {
            Refused("Windows bu dosyayı o klasöre yazmaya izin vermiyor. Başka bir klasör seçin.", "kapali", "liste.xlsx");
        }

        Assert.Empty(folder.Files("kapali"));
    }

    /// <summary>It comes under another name first, and can neither get its own nor be taken away.</summary>
    [Fact]
    public void Where_nothing_may_be_deleted_the_person_is_told_what_was_left()
    {
        Refusal? refused;
        using (Forbidden(FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles))
        {
            refused = FileWriter.Write(folder.Of("kapali", "liste.xlsx"), New);
        }

        var left = Assert.Single(folder.Files("kapali"));
        Assert.Equal(left, refused!.Left);
        Assert.Equal(
            "Kaydedilemedi: liste.xlsx. Windows bu dosyayı o klasöre yazmaya izin vermiyor. Başka bir klasör seçin. "
                + $"Klasörde “{left}” adında fazladan bir dosya kaldı; Windows silmeye izin vermedi.",
            FileTexts.NotSaved("liste.xlsx", refused.Why, refused.Left));
    }

    /// <summary>The disk is full halfway, or the stick is pulled out.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_that_cannot_be_written_to_its_end_changes_nothing(bool isThere)
    {
        if (isThere)
        {
            File.WriteAllText(Target, "eski");
        }

        var refused = FileWriter.Write(Target, New, path => new FullDisk(path));

        Assert.Equal("Kaydedilemedi: liste.xlsx. Diskte yer kalmadı. Yer açın ya da başka bir yer seçin.", FileTexts.NotSaved("liste.xlsx", refused!.Why, refused.Left));
        Assert.Equal(isThere ? ["liste.xlsx"] : [], folder.Files());
        Assert.Equal(isThere ? "eski" : null, isThere ? File.ReadAllText(Target) : null);
    }

    [Fact]
    public void The_new_one_is_hidden_and_open_to_others_as_the_old_one_was()
    {
        File.WriteAllText(Target, "eski");
        var file = new FileInfo(Target);
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var rights = file.GetAccessControl();
        rights.AddAccessRule(new(everyone, FileSystemRights.Read, AccessControlType.Allow));
        file.SetAccessControl(rights);
        file.Attributes |= FileAttributes.Hidden;

        Assert.Null(FileWriter.Write(Target, New));

        Assert.Equal(New, File.ReadAllBytes(Target));
        file.Refresh();
        Assert.True(file.Attributes.HasFlag(FileAttributes.Hidden));
        Assert.Contains(
            file.GetAccessControl().GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            rule => rule.IdentityReference == everyone);
        Assert.Equal(["liste.xlsx"], folder.Files());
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
        Assert.Equal("Kaydedilemedi: liste.xlsx. " + words, FileTexts.NotSaved("liste.xlsx", refused.Why, refused.Left));
        // Nothing half written lies beside it.
        Assert.DoesNotContain(Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories), file => Path.GetFileName(file) != "liste.xlsx");
    }

    /// <summary>The folder "kapali", in which the one who runs the tests may not do this until it is over.</summary>
    private Undo Forbidden(FileSystemRights what)
    {
        var closed = new DirectoryInfo(folder.Of()).CreateSubdirectory("kapali");
        var rule = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!, what, InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);
        var rights = closed.GetAccessControl();
        rights.AddAccessRule(rule);
        closed.SetAccessControl(rights);
        return new(() =>
        {
            rights.RemoveAccessRule(rule);
            closed.SetAccessControl(rights);
        });
    }

    private sealed class Undo(Action work) : IDisposable
    {
        public void Dispose() => work();
    }

    /// <summary>Takes the first half, and then there is no room any more.</summary>
    private sealed class FullDisk(string path) : FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            base.Write(buffer[..(buffer.Length / 2)]);
            throw new IOException("", unchecked((int)0x80070070));
        }
    }
}
