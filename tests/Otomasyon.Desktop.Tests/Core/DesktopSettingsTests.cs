using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class DesktopSettingsTests : IDisposable
{
    private const string File = "ayarlar.json";
    private const string Broken = "ayarlar.json.bozuk";

    private readonly TempFolder folder = new();
    private readonly TestLogs logs = new();

    public void Dispose()
    {
        folder.Dispose();
        logs.Dispose();
    }

    [Fact]
    public void Everything_is_there_again_at_the_next_start()
    {
        var settings = Start();
        settings.Server = new Uri("https://sunucu.ornek.com:8443/");
        settings.Remember("ayse");
        settings.Remember("Mehmet");
        settings.Keep("ayse", LocationPreference.StorageKey, "MAGAZA");

        var next = Start();

        Assert.Equal(new Uri("https://sunucu.ornek.com:8443/"), next.Server);
        Assert.Equal(["Mehmet", "ayse"], next.Names);
        Assert.Equal("MAGAZA", next.Recall("ayse", LocationPreference.StorageKey));
        Assert.Empty(logs.Lines);
    }

    [Fact]
    public void A_first_start_has_nothing_and_writes_nothing()
    {
        var settings = Start();

        Assert.Null(settings.Server);
        Assert.Empty(settings.Names);
        Assert.Empty(Directory.GetFiles(folder.Path));
        Assert.Empty(logs.Lines);
    }

    [Fact]
    public void A_folder_that_is_missing_is_made()
    {
        var missing = System.IO.Path.Combine(folder.Path, "Otomasyon", "Masaustu");
        new DesktopSettings(missing, logs.CreateLogger<DesktopSettings>()).Remember("ayse");

        Assert.Equal(["ayse"], new DesktopSettings(missing, logs.CreateLogger<DesktopSettings>()).Names);
        Assert.Empty(logs.Lines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"server":"https://sunucu.ornek.com","names":["ay""")]
    [InlineData("""{"names":"ayse"}""")]
    [InlineData("\0\0\0\0")]
    public void A_file_that_cannot_be_read_is_set_aside_and_the_program_goes_on_without(string content)
    {
        System.IO.File.WriteAllText(folder.File(File), content);

        var settings = Start();

        Assert.Empty(settings.Names);
        Assert.Equal(content, System.IO.File.ReadAllText(folder.File(Broken)));
        Assert.False(System.IO.File.Exists(folder.File(File)));
        Assert.Contains(logs.Lines, line => line.Contains(Broken, StringComparison.Ordinal));

        settings.Remember("ayse");
        Assert.Equal(["ayse"], Start().Names);
    }

    /// <summary>As a backup, a virus scanner or an editor has it open: nothing is wrong with what stands in it.</summary>
    [Theory]
    [InlineData(FileShare.Read)]
    [InlineData(FileShare.ReadWrite | FileShare.Delete)]
    public void A_good_file_that_another_program_has_open_is_read_all_the_same(FileShare share)
    {
        Start().Remember("ayse");
        using var other = new FileStream(folder.File(File), FileMode.Open, FileAccess.ReadWrite, share);

        var settings = Start();

        Assert.Equal(["ayse"], settings.Names);
        Assert.Equal([folder.File(File)], Directory.GetFiles(folder.Path));
        Assert.Empty(logs.Lines);
    }

    [Fact]
    public void One_that_another_program_holds_shut_for_a_moment_is_waited_for()
    {
        Start().Remember("ayse");
        var other = new FileStream(folder.File(File), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var letsGo = new Thread(() =>
        {
            Thread.Sleep(100);
            other.Dispose();
        });
        letsGo.Start();

        var settings = Start();
        letsGo.Join();

        Assert.Equal(["ayse"], settings.Names);
        Assert.Empty(logs.Lines);
    }

    [Fact]
    public void One_that_stays_shut_is_not_lost_the_program_starts_without_it_and_puts_it_aside_before_it_writes()
    {
        Start().Remember("ayse");
        var before = System.IO.File.ReadAllText(folder.File(File));
        DesktopSettings settings;
        using (new FileStream(folder.File(File), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            settings = Start();
            Assert.Empty(settings.Names);

            settings.Remember("mehmet");
            Assert.Equal(["mehmet"], settings.Names);
        }

        Assert.Equal(before, System.IO.File.ReadAllText(folder.File(File)));
        Assert.False(System.IO.File.Exists(folder.File(Broken)));

        settings.Remember("zeynep");

        Assert.Equal(before, System.IO.File.ReadAllText(folder.File(Broken)));
        Assert.Equal(["zeynep", "mehmet"], Start().Names);
    }

    [Fact]
    public void One_that_stopped_while_it_was_written_leaves_the_old_settings()
    {
        Start().Remember("ayse");
        System.IO.File.WriteAllText(folder.File(File + ".yeni"), """{"names":["meh""");

        var settings = Start();
        Assert.Equal(["ayse"], settings.Names);

        settings.Remember("mehmet");
        Assert.Equal(["mehmet", "ayse"], Start().Names);
        Assert.Equal([folder.File(File)], Directory.GetFiles(folder.Path));
    }

    [Fact]
    public void What_is_missing_in_the_file_is_missing_and_no_reason_to_drop_the_rest()
    {
        System.IO.File.WriteAllText(folder.File(File), """{"names":[null,"ayse"],"people":{"ayse":null,"mehmet":{"otomasyon.lokasyon":"DEPO"}},"computer":null}""");

        var settings = Start();

        Assert.Equal(["ayse"], settings.Names);
        Assert.Null(settings.Recall("ayse", LocationPreference.StorageKey));
        Assert.Null(settings.Recall("mehmet", LocationPreference.StorageKey));
    }

    [Theory]
    [InlineData("http://sunucu.ornek.com")]
    [InlineData("https://ayse:sifre@sunucu.ornek.com")]
    public void An_address_somebody_wrote_into_the_file_has_to_be_as_safe_as_a_typed_one(string address)
    {
        System.IO.File.WriteAllText(folder.File(File), $$"""{"server":"{{address}}","names":["ayse"]}""");

        var settings = Start();

        Assert.Null(settings.Server);
        Assert.Equal(["ayse"], settings.Names);
    }

    [Theory]
    [InlineData("http://sunucu.ornek.com")]
    [InlineData("https://ayse:GIZLI-SIFRE@sunucu.ornek.com")]
    public void An_address_that_is_not_as_safe_cannot_be_set_and_the_one_before_it_stays(string address)
    {
        var settings = Start();
        settings.Server = new Uri("https://sunucu.ornek.com:8443/");

        var refused = Assert.Throws<ArgumentException>(() => settings.Server = new Uri(address));

        Assert.DoesNotContain("GIZLI", refused.ToString(), StringComparison.Ordinal);
        Assert.Equal(new Uri("https://sunucu.ornek.com:8443/"), settings.Server);
        Assert.Equal(settings.Server, Start().Server);
    }

    [Fact]
    public void A_disk_that_takes_nothing_stops_nobody()
    {
        // A file where the folder should be.
        var blocked = folder.File("dolu");
        System.IO.File.WriteAllText(blocked, "");
        var settings = new DesktopSettings(blocked, logs.CreateLogger<DesktopSettings>());

        settings.Remember("ayse");

        Assert.Equal(["ayse"], settings.Names);
        Assert.Single(logs.Lines);
    }

    [Fact]
    public void Names_stand_newest_first_each_once_whatever_its_case()
    {
        var settings = Start();
        settings.Remember("ayse");
        settings.Remember("mehmet");
        settings.Keep("ayse", LocationPreference.StorageKey, "MAGAZA");

        settings.Remember("AYSE");

        Assert.Equal(["AYSE", "mehmet"], settings.Names);
        Assert.Equal("MAGAZA", Start().Recall("ayse", LocationPreference.StorageKey));
    }

    [Fact]
    public void The_eleventh_name_pushes_out_the_oldest_with_all_that_was_kept_for_it()
    {
        var settings = Start();
        settings.Remember("kisi0");
        settings.Keep("kisi0", LocationPreference.StorageKey, "MAGAZA");
        foreach (var number in Enumerable.Range(1, 10))
        {
            settings.Remember($"kisi{number}");
        }

        Assert.Equal(Enumerable.Range(1, 10).Reverse().Select(number => $"kisi{number}"), settings.Names);
        Assert.DoesNotContain("MAGAZA", System.IO.File.ReadAllText(folder.File(File)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_name_that_is_taken_off_the_list_leaves_nothing_behind()
    {
        var settings = Start();
        settings.Remember("ayse");
        settings.Remember("mehmet");
        settings.Keep("ayse", LocationPreference.StorageKey, "MAGAZA");

        settings.Forget("Ayse");

        Assert.Equal(["mehmet"], Start().Names);
        var left = System.IO.File.ReadAllText(folder.File(File));
        Assert.DoesNotContain("ayse", left, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MAGAZA", left, StringComparison.Ordinal);
    }

    [Fact]
    public void What_the_screens_of_a_forgotten_name_remember_lasts_until_the_program_ends()
    {
        var settings = Start();
        settings.Keep("ayse", LocationPreference.StorageKey, "MAGAZA");

        Assert.Equal("MAGAZA", settings.Recall("ayse", LocationPreference.StorageKey));
        Assert.DoesNotContain("MAGAZA", System.IO.File.ReadAllText(folder.File(File)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_location_is_each_persons_own_and_the_label_sheet_is_the_computers()
    {
        var settings = Start();
        settings.Remember("ayse");
        settings.Remember("mehmet");
        var (ayse, mehmet) = (new PersonPreferences(settings, "ayse"), new PersonPreferences(settings, "mehmet"));

        await ayse.WriteAsync(LocationPreference.StorageKey, "MAGAZA");
        await ayse.WriteAsync(LabelPrintSettings.StorageKey, "24lü");
        settings.Forget("ayse");

        Assert.Null(await mehmet.ReadAsync(LocationPreference.StorageKey));
        Assert.Equal("24lü", await mehmet.ReadAsync(LabelPrintSettings.StorageKey));
        Assert.Equal("24lü", Start().Recall("mehmet", LabelPrintSettings.StorageKey));
    }

    private DesktopSettings Start() => new(folder.Path, logs.CreateLogger<DesktopSettings>());
}
