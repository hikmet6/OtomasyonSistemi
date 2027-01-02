using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Settings;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.SignIn;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Tests.Shell;
using Otomasyon.Desktop.Update;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Desktop.Tests;

/// <summary>Every screen around the workspaces, with the longest texts it can have: it has room on a small screen, can be read, and each part has a name.</summary>
public sealed class ScreensTests
{
    /// <summary>What a window that fills a screen of 1366 x 768 at 150 % has below its title bar and above the taskbar.</summary>
    private static readonly Size Small = new(910, 432);

    /// <summary>The settings without the edges and the title bar of Windows.</summary>
    private static readonly Size InSettings = new(644, 381);

    private static readonly Dictionary<string, Func<ProgramStage, FrameworkElement>> All = new()
    {
        ["people"] = _ => new PeopleCard([new("ayse", null), new("uzun.kullanici-adi-uzun.kullanici-adi-uzun.kullanici-adi", null)]),
        ["password"] = _ =>
        {
            var card = new PasswordCard("uzun.kullanici-adi-uzun.kullanici-adi-uzun.kullanici-adi", canGoBack: true, () => true);
            card.Say(LoginTexts.Waiting + Environment.NewLine + DesktopTexts.ComputerNotKept);
            return card;
        },
        ["name and password"] = _ => new PasswordCard(null, canGoBack: true, () => true),
        ["waiting"] = stage =>
        {
            var card = new WaitingCard(stage.Core.SignIn.ComputerName);
            card.Say(LoginTexts.StillWaiting + Environment.NewLine + DesktopTexts.ComputerNotKept, NoteKind.Warning);
            return card;
        },
        ["not reached"] = _ =>
        {
            var card = new NotReachedCard();
            card.SayReason(DesktopTexts.ServerNotReached);
            return card;
        },
        ["address"] = stage =>
        {
            var form = new ServerForm(stage.Core.ServerCheck, FakeServer.Address, canCancel: true);
            form.Say(DesktopTexts.CertificateNotTrusted);
            return new Card { Title = ProgramTexts.ServerAddress, Text = ProgramTexts.ServerText, Content = form };
        },
        ["sign-in and a download"] = stage => SigningIn(stage, new UpdateStatus(UpdateState.Downloading, "2027.101.903", 100), ready: null),
        ["sign-in and a new version"] = stage => SigningIn(stage, new UpdateStatus(UpdateState.Ready, "2027.101.903"), UpdateTexts.Offer(triedInVain: false)),
        ["sign-in and a version tried in vain"] = stage => SigningIn(stage, new UpdateStatus(UpdateState.Ready, "2027.101.903"), UpdateTexts.Offer(triedInVain: true)),
        ["new version"] = _ => new UpdateLine { Words = { Text = UpdateTexts.Offer(triedInVain: false) } },
        ["version tried in vain"] = _ => new UpdateLine { Words = { Text = UpdateTexts.Offer(triedInVain: true) } },
        ["restarting"] = _ => new Card { Title = UpdateTexts.Restarting, Text = UpdateTexts.RestartingText },
        ["closing"] = _ => new Card { Title = ProgramTexts.Closing, Text = ProgramTexts.ClosingText },
        ["runtime missing"] = _ => Problems(Problem.Of(TabProblem.RuntimeMissing, Folder)),
        ["runtime too old"] = _ => Problems(Problem.Of(TabProblem.RuntimeTooOld, Folder)),
        ["browser folder"] = _ => Problems(Problem.Of(TabProblem.FolderNotWritable, Folder)),
        ["browser not started"] = _ => Problems(Problem.Of(TabProblem.NotStarted, Folder)),
        ["no right"] = _ => Problems(Problem.Of(DataFolderProblem.NoRight, Folder)),
        ["disk full"] = _ => Problems(Problem.Of(DataFolderProblem.DiskFull, Folder)),
        ["folder not there"] = _ => Problems(Problem.Of(DataFolderProblem.NotThere, Folder)),
        ["open without an answer"] = _ => Problems(Problem.Of(OtherInstance.NoAnswer)),
        ["open as administrator"] = _ => Problems(Problem.Of(OtherInstance.NoRight)),
        ["not started"] = _ => Problems(Problem.NotStarted),
        ["settings 0"] = stage => Settings(stage, 0),
        ["settings 1"] = stage => Settings(stage, 1),
        ["settings 2"] = stage => Settings(stage, 2),
        ["settings 3"] = stage => Settings(stage, 3),
    };

    private const string Folder = @"C:\Users\uzun.kullanici-adi\AppData\Local\Otomasyon\Masaustu\WebView2";

    private static readonly Uri LongServer = new("https://stok.yeni-adresi-uzun-olan-bir-sirket.com.tr.yanlis-yer.ornek:8443");

    public static TheoryData<string> Names => [.. All.Keys];

    public static MatrixTheoryData<string, double> NamesAndScales => new(All.Keys, [1, 1.25, 1.5, 1.75, 2]);

    [Theory]
    [MemberData(nameof(NamesAndScales))]
    public Task It_has_room_on_a_small_screen_at_any_scale(string name, double scale) => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var screen = Make(name, stage);
        _ = new Seen(screen, name.StartsWith("settings", StringComparison.Ordinal) ? InSettings : Small, scale);

        // A long name of a person ends in dots; it is there whole in the tooltip.
        Assert.Empty(Themed.CutOff(screen));
        Assert.True(screen.DesiredSize.Height <= Small.Height, $"{screen.DesiredSize.Height}");
        return Task.CompletedTask;
    });

    [Theory]
    [MemberData(nameof(Names))]
    public Task It_can_be_read(string name) => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var screen = Make(name, stage);
        _ = new Seen(screen, Small);

        Assert.All(
            Painting.Of((Visual)screen.Parent, Themed.Colour("PageBrush")),
            ink => Assert.True(ink.Ground == ink.Colour || ink.Contrast >= (ink.IsText ? 4.5 : ink.Colour == Themed.Colour("LineBrush") ? 1 : 3), $"{ink.Where}: {ink.Contrast:0.00}:1"));
        return Task.CompletedTask;
    });

    [Theory]
    [MemberData(nameof(Names))]
    public Task Each_part_one_can_reach_has_a_name(string name) => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var seen = new Seen(Make(name, stage), Small);

        Assert.All(seen.All<Control>().Where(part => part is Button or TextBox or PasswordBox or ListBox or ListBoxItem), part =>
        {
            var spoken = UIElementAutomationPeer.CreatePeerForElement(part)?.GetName() ?? part.DataContext?.ToString();
            Assert.False(string.IsNullOrWhiteSpace(spoken), part.ToString());
            Assert.DoesNotContain("<svg", spoken, StringComparison.Ordinal);
            Assert.DoesNotContain("<path", spoken, StringComparison.Ordinal);
        });
        return Task.CompletedTask;
    });

    [Theory]
    [MemberData(nameof(Names))]
    public Task With_Tab_one_goes_down_or_to_the_right_and_comes_to_every_button_and_field(string name) => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var screen = Make(name, stage);
        var seen = new Seen(screen, Small);

        var stops = TabOrder.In(screen).Cast<FrameworkElement>().ToList();
        Assert.All(stops.Zip(stops.Skip(1)), step =>
        {
            var (from, to) = (PlaceOf(step.First), PlaceOf(step.Second));
            Assert.True(to.Top >= from.Bottom || to.Left >= from.Right, $"{Seen.Name(step.First)} -> {Seen.Name(step.Second)}");
        });
        Assert.Empty(seen.All<Control>().Where(part => part is Button or TextBox or PasswordBox).Except(stops.OfType<Control>()).Select(Seen.Name));
        return Task.CompletedTask;

        Rect PlaceOf(FrameworkElement part) => part.TransformToAncestor(screen).TransformBounds(new Rect(part.RenderSize));
    });

    [Theory]
    [InlineData("sign-in and a download")]
    [InlineData("sign-in and a new version")]
    [InlineData("sign-in and a version tried in vain")]
    public Task What_is_said_of_a_new_version_stands_beside_the_cards_on_a_small_screen_too(string name) => ProgramStage.RunAsync(stage =>
    {
        var screen = All[name](stage);
        _ = new Seen(screen, Small);

        Assert.True(RightOf("Update") < RightOf("Place") - Themed.Part<Card>(screen).ActualWidth);
        return Task.CompletedTask;

        double RightOf(string part)
        {
            var element = (FrameworkElement)screen.FindName(part);
            return element.TranslatePoint(new Point(element.ActualWidth, 0), screen).X;
        }
    });

    /// <summary>The keyboard is in the password then, or in a page.</summary>
    [Fact]
    public Task A_screen_reader_says_that_a_new_version_is_there_and_not_each_percent_before() => ProgramStage.RunAsync(stage =>
    {
        var view = new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => true);
        var line = new UpdateLine { Visibility = Visibility.Collapsed };
        _ = new Seen(new StackPanel { Children = { view, line } });
        ScreenReader.Listens(() =>
        {
            view.ShowUpdate(new UpdateStatus(UpdateState.Downloading, "2027.101.903", 40), ready: null);
            view.ShowUpdate(new UpdateStatus(UpdateState.Downloading, "2027.101.903", 41), ready: null);
            Assert.False(ScreenReader.Heard(view.UpdateWords));

            view.ShowUpdate(new UpdateStatus(UpdateState.Ready, "2027.101.903"), UpdateTexts.Offer(triedInVain: false));
            line.Visibility = Visibility.Visible;
        });

        Assert.All([view.UpdateWords, line.Words], words =>
        {
            Assert.True(ScreenReader.Heard(words));
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(words));
        });
        return Task.CompletedTask;
    });

    /// <summary>Three people with an open workspace, of whom the sign-in knows no name any more, and all the names it keeps.</summary>
    /// <param name="triedInVain">What is said beside the card of a version that lies ready; null while none does.</param>
    [Theory]
    [InlineData(1.25, false, null)]
    [InlineData(1.5, false, null)]
    [InlineData(1.5, true, null)]
    [InlineData(1.25, false, false)]
    [InlineData(1.5, true, false)]
    [InlineData(1.5, true, true)]
    public Task With_everybody_it_can_know_the_sign_in_lets_only_the_names_scroll(double scale, bool hasNote, bool? triedInVain) => ProgramStage.RunAsync(async stage =>
    {
        foreach (var name in new[] { "ayse", "mehmet", "can" })
        {
            await stage.SignInAsync(name, tabs: 3);
        }

        stage.Workspaces.SwitchUser();
        stage.PackagedServer = new Uri("https://stok.eski-adresi-uzun-olan-bir-sirket.com.tr");
        stage.Core.Settings.Server = LongServer;
        foreach (var number in Enumerable.Range(1, DesktopSettings.MostNames))
        {
            stage.Core.Settings.Remember($"kullanici.{number}");
        }

        var view = new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => false);
        if (hasNote)
        {
            view.Say(DesktopTexts.NoRoom + Environment.NewLine + DesktopTexts.ComputerNotKept);
        }

        if (triedInVain is { } inVain)
        {
            view.ShowUpdate(new UpdateStatus(UpdateState.Ready, "2027.101.903"), UpdateTexts.Offer(inVain));
        }

        // A screen of 1366 x 768 at this scale, without the title bar and the taskbar.
        var room = new Size(1366 / scale, (768 / scale) - 80);
        var seen = new Seen(view, room, scale);

        Assert.Equal(DesktopSettings.MostNames + Workspaces.Most, seen.All<PersonRow>().Count);
        Assert.Empty(Themed.CutOff(view));
        Assert.All([Place(seen.All<TextBlock>()[0]), Place(seen.Button("Başka kullanıcı")), Place(view.Server), Place(seen.Button("Ayarlar"))], place => Assert.True(new Rect(room).Contains(place), $"{place}"));

        AssertWhole(view.Server);

        var warning = Place(view.OtherServer);
        Assert.True(new Rect(room).Contains(warning) && warning.Left > Place(seen.The<Card>()).Right, $"{warning}");

        // Two rows at least, or nobody would see that there are more.
        var scroll = seen.The<ScrollViewer>();
        Assert.True(scroll.ViewportHeight >= 2 * seen.All<PersonRow>()[0].ActualHeight, $"{scroll.ViewportHeight}");
        Assert.True(scroll.ScrollableHeight > 0);

        if (triedInVain is not null)
        {
            var offer = Place(view.Update);
            Assert.All([offer, Place(view.UpdateWords), Place(seen.Button(UpdateTexts.Restart))], place => Assert.True(new Rect(room).Contains(place), $"{place}"));
            Assert.True(offer.Right < Place(seen.The<Card>()).Left, $"{offer}");
        }

        Rect Place(FrameworkElement part) => part.TransformToAncestor(view).TransformBounds(new Rect(part.RenderSize));
    });

    /// <summary>On a large screen nobody looks at its edge while they type a password.</summary>
    [Theory]
    [InlineData(1366, 704)]
    [InlineData(1920, 1000)]
    [InlineData(3840, 2080)]
    public Task The_warning_about_the_server_stands_close_to_the_card_however_wide_the_window_is(double width, double height) => ProgramStage.RunAsync(stage =>
    {
        stage.PackagedServer = new Uri("https://stok.ornek");
        var view = new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => false);
        var seen = new Seen(view, new Size(width, height));

        var card = seen.The<Card>();
        var gap = view.OtherServer.TranslatePoint(new Point(0, 0), card).X - card.ActualWidth;

        Assert.InRange(gap, 8, 40);
        return Task.CompletedTask;
    });

    /// <summary>Whose server it is stands at the end of an address, and an end that is cut off could hide the wrong one.</summary>
    [Fact]
    public Task The_address_of_the_server_is_there_to_its_end_however_long_it_is() => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Remember("ayse");
        stage.PackagedServer = new Uri("https://stok.ornek");
        // The longest a name can be: four parts of 63, which have no place to break at.
        stage.Core.Settings.Server = new Uri("https://" + string.Join('.', Enumerable.Repeat(new string('m', 63), 3)) + "." + new string('m', 57) + ".ornek:65535");
        var view = new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => false);
        var seen = new Seen(view, Small, 1.5);

        AssertWhole(view.Server);
        Assert.Empty(Themed.CutOff(view));
        Assert.All(new FrameworkElement[] { view.Server, view.OtherServer, seen.Button("Ayarlar") }, part =>
            Assert.True(new Rect(Small).Contains(part.TransformToAncestor(view).TransformBounds(new Rect(part.RenderSize))), part.ToString()));
        return Task.CompletedTask;
    });

    /// <summary>All of its words have their place in its lines; WPF says nothing of what it has put dots for.</summary>
    private static void AssertWhole(TextBlock text)
    {
        var free = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
        free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var lines = Math.Round(text.ActualHeight / free.DesiredSize.Height);
        Assert.True(free.DesiredSize.Width <= lines * text.ActualWidth, $"{free.DesiredSize.Width} in {lines} x {text.ActualWidth}");
    }

    /// <summary>A step of the sign-in stands in its view, which has a button more.</summary>
    private static FrameworkElement Make(string name, ProgramStage stage)
    {
        var screen = All[name](stage);
        if (screen is not SignInStep step)
        {
            return screen;
        }

        var view = new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => false);
        view.Place.Child = step;
        return view;
    }

    private static ProblemCard Problems(Problem problem)
    {
        var card = new ProblemCard(problem);
        card.SayStill();
        return card;
    }

    /// <summary>The largest card of them all stands over the line.</summary>
    private static SignInView SigningIn(ProgramStage stage, UpdateStatus status, string? ready)
    {
        var view = new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => true);
        var card = new WaitingCard(stage.Core.SignIn.ComputerName);
        card.Say(LoginTexts.StillWaiting + Environment.NewLine + DesktopTexts.ComputerNotKept, NoteKind.Warning);
        ((Border)view.FindName("Place")).Child = card;
        view.ShowUpdate(status, ready);
        return view;
    }

    private static FrameworkElement Settings(ProgramStage stage, int section)
    {
        var window = new SettingsWindow(stage.Core, stage.Questions, "1.2.3", stage.Updates, () => { });
        ((ListBox)window.FindName("Sections")).SelectedIndex = section;
        var inside = (FrameworkElement)window.Content;
        window.Content = null;
        return inside;
    }
}
