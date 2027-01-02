using System.Windows;
using System.Windows.Threading;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Tests.Windows;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Tests.Files;

/// <summary>What is ours about the save window of Windows. It is not opened here: it shows the folders of whoever runs the tests.</summary>
[Collection(Windows.InFrontTests.Collection)]
public sealed class SaveWindowTests(UiThread ui) : IClassFixture<UiThread>
{
    [Fact]
    public void It_opens_with_the_name_and_the_kind_and_asks_nothing_of_its_own() => ui.Run(() =>
    {
        var excel = SaveWindow.Make("liste.xlsx", FileKind.Of(ExcelFile.ContentType));
        Assert.Equal(("liste.xlsx", "xlsx", "Excel dosyası (*.xlsx)|*.xlsx"), (excel.FileName, excel.DefaultExt, excel.Filter));
        // Whether to replace a file is asked by us: a question of Windows over this window could not be closed when the workspace is locked.
        Assert.False(excel.OverwritePrompt);

        var other = SaveWindow.Make("veri", FileKind.Of("text/plain"));
        Assert.Equal(("", "Bütün dosyalar (*.*)|*.*"), (other.DefaultExt, other.Filter));
    });

    /// <summary>It shows the name of a file, and the workspace may be locked while it stands. In its place two windows of ours, which come to the front.</summary>
    [Fact(Explicit = true)]
    public void It_stands_while_it_is_wanted_and_then_goes_with_what_it_has_opened() => ui.Run(() =>
    {
        var main = Trial(600);
        main.Show();
        var asking = Trial(400, main);
        var warning = Trial(200);
        var wanted = true;
        List<string> heard = [];
        asking.ContentRendered += (_, _) => asking.Dispatcher.BeginInvoke(() =>
        {
            // Only one that is shown can have another over it.
            warning.Owner = asking;
            warning.ShowDialog();
        });
        warning.ContentRendered += (_, _) => After(TimeSpan.FromSeconds(0.5), () =>
        {
            heard.Add("not wanted any more");
            wanted = false;
        });
        After(TimeSpan.FromSeconds(8), () =>
        {
            heard.Add("still there");
            warning.Close();
            asking.Close();
        });
        warning.Closed += (_, _) => heard.Add("the warning");
        asking.Closed += (_, _) => heard.Add("the window");

        Assert.Equal(7, SaveWindow.WhileWanted(main, () => wanted, () =>
        {
            asking.ShowDialog();
            return 7;
        }));
        main.Close();

        Assert.Equal(["not wanted any more", "the warning", "the window"], heard);
    });

    private static Window Trial(int width, Window? over = null) => new()
    {
        Title = "Otomasyon denemesi", Content = "Kısa bir deneme", Width = width, Height = width / 2, Owner = over, ShowInTaskbar = over is null,
        WindowStartupLocation = over is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
    };

    private static void After(TimeSpan time, Action work)
    {
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            work();
        };
        timer.Start();
    }
}
