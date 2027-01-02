using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.Desktop.Shell;

/// <summary>The navy rail at the left edge: whose program it is, the ways to what waits with how much it is, and the time.</summary>
internal sealed partial class Rail : UserControl, IDisposable
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>The longer side of a logo in the pixels of a screen at 400 %. It may come with 3000, which would be 36 MB in memory.</summary>
    private const int LogoPixels = 160;

    private ITimer? nextMinute;

    public Rail() => InitializeComponent();

    /// <summary>"Menü" was pressed: with the keyboard (true), or otherwise.</summary>
    public event Action<bool>? MenuRequested;

    /// <summary>A screen was asked for, by its route.</summary>
    public event Action<string>? ScreenRequested;

    public void Show(Workspace workspace, TimeProvider clock)
    {
        workspace.Brand.Changed += () => ShowCompany(workspace);
        workspace.PropertyChanged += (_, change) =>
        {
            // Whoever shows the name reads it anew as it opens.
            if (change.PropertyName == nameof(Workspace.Locked) && workspace.Locked is null)
            {
                RefreshCompany(workspace);
            }
        };
        ShowCompany(workspace);
        RefreshCompany(workspace);

        workspace.Notifications.Changed += () => ShowNotifications(workspace.Notifications);
        ShowNotifications(workspace.Notifications);
        workspace.Pending.Changed += () => ShowTasks(workspace.Pending);
        ShowTasks(workspace.Pending);

        nextMinute = clock.CreateTimer(_ => ShowTime(clock.GetLocalNow()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        ShowTime(clock.GetLocalNow());
    }

    public void Dispose() => nextMinute?.Dispose();

    /// <summary>The first letters of its first two words, or the first two letters of its only one; signs such as "&amp;" are no word.</summary>
    internal static string LettersOf(string? company)
    {
        string[] words = [.. (company ?? "").Split(' ').Select(word => string.Concat(word.Where(char.IsLetterOrDigit))).Where(word => word.Length > 0)];
        return words switch
        {
            [] => LettersOf(ProgramTexts.Name),
            [var only] => only[..Math.Min(2, only.Length)].ToUpper(Turkish),
            [var first, var second, ..] => string.Concat(first[0], second[0]).ToUpper(Turkish),
        };
    }

    private async void RefreshCompany(Workspace workspace)
    {
        // Another name or logo says so itself. The same one is asked for again where it could not be had before.
        if (await workspace.Brand.RefreshAsync() && Logo.Source is null)
        {
            ShowCompany(workspace);
        }
    }

    /// <summary>The logo, and the letters until it is there and when it cannot be had.</summary>
    private async void ShowCompany(Workspace workspace)
    {
        var (name, address) = (workspace.Brand.Name, workspace.Brand.LogoAddress);
        Company.Text = LettersOf(name);
        foreach (var plate in new FrameworkElement[] { Company, Logo })
        {
            plate.ToolTip = name;
            AutomationProperties.SetName(plate, name ?? ProgramTexts.Name);
        }

        var picture = address is null ? null : Draw(await workspace.Logo.ReadAsync(address));
        if (address == workspace.Brand.LogoAddress)
        {
            Logo.Source = picture;
            Logo.Visibility = picture is null ? Visibility.Collapsed : Visibility.Visible;
            Company.Visibility = picture is null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static BitmapImage? Draw(CompanyPicture? picture)
    {
        if (picture is null)
        {
            return null;
        }

        try
        {
            var size = BitmapFrame.Create(new MemoryStream(picture.Content), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var turn = TurnOf(size);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (size.PixelWidth >= size.PixelHeight)
            {
                image.DecodePixelWidth = Math.Min(size.PixelWidth, LogoPixels);
            }
            else
            {
                image.DecodePixelHeight = Math.Min(size.PixelHeight, LogoPixels);
            }

            image.Rotation = turn;
            image.StreamSource = new MemoryStream(picture.Content);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception exception) when (exception is NotSupportedException or FormatException or IOException or ArgumentException or OverflowException or COMException)
        {
            // The server looks at the head of a picture only: the rest may be broken.
            return null;
        }
    }

    /// <summary>
    /// How a photograph is to be turned: a JPEG may lie on its side and say so, and the pages follow that. A mirrored one, which no camera makes, stays as it is.
    /// </summary>
    private static Rotation TurnOf(BitmapFrame picture)
    {
        try
        {
            return picture.Decoder is JpegBitmapDecoder && picture.Metadata is BitmapMetadata said
                ? said.GetQuery("/app1/ifd/{ushort=274}") switch
                {
                    (ushort)3 => Rotation.Rotate180,
                    (ushort)6 => Rotation.Rotate90,
                    (ushort)8 => Rotation.Rotate270,
                    _ => Rotation.Rotate0,
                }
                : Rotation.Rotate0;
        }
        catch (Exception exception) when (exception is NotSupportedException or IOException or ArgumentException or InvalidOperationException or COMException)
        {
            // What is written beside the picture is broken; the picture need not be.
            return Rotation.Rotate0;
        }
    }

    private void ShowNotifications(NotificationFeed feed)
    {
        Notifications.Count = feed.Unread;
        // Not while they are on their way for the first time: then there is no number either, and nothing is wrong.
        Notifications.ToolTip = feed.Error is null ? null : NotificationTexts.Unreadable;
    }

    private void ShowTasks(PendingWork work) => Tasks.Count = work.Total;

    private void ShowTime(DateTimeOffset now)
    {
        Date.Text = now.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        Time.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        nextMinute!.Change(TimeSpan.FromTicks(TimeSpan.TicksPerMinute - (now.Ticks % TimeSpan.TicksPerMinute)), Timeout.InfiniteTimeSpan);
    }

    private void OnMenu(object sender, RoutedEventArgs e) => MenuRequested?.Invoke(InputManager.Current.MostRecentInputDevice is KeyboardDevice);

    private void OnNotifications(object sender, RoutedEventArgs e) => ScreenRequested?.Invoke(NotificationTexts.Path);

    private void OnTasks(object sender, RoutedEventArgs e) => ScreenRequested?.Invoke(PendingRoutes.Tasks);
}
