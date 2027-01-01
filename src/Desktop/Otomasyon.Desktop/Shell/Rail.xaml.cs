using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.Desktop.Shell;

/// <summary>The navy rail at the left edge: whose program it is, the ways to what waits with how much it is, and the time.</summary>
internal sealed partial class Rail : UserControl, IDisposable
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private ITimer? nextMinute;

    public Rail() => InitializeComponent();

    /// <summary>"Menü" was pressed: with the keyboard (true), or otherwise.</summary>
    public event Action<bool>? MenuRequested;

    /// <summary>A screen was asked for, by its route.</summary>
    public event Action<string>? ScreenRequested;

    public void Show(Workspace workspace, TimeProvider clock)
    {
        workspace.Brand.Changed += () => ShowCompany(workspace.Brand.Name);
        workspace.PropertyChanged += (_, change) =>
        {
            // Whoever shows the name reads it anew as it opens.
            if (change.PropertyName == nameof(Workspace.Locked) && workspace.Locked is null)
            {
                _ = workspace.Brand.RefreshAsync();
            }
        };
        ShowCompany(workspace.Brand.Name);
        _ = workspace.Brand.RefreshAsync();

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
            [] => LettersOf(FrameTexts.Program),
            [var only] => only[..Math.Min(2, only.Length)].ToUpper(Turkish),
            [var first, var second, ..] => string.Concat(first[0], second[0]).ToUpper(Turkish),
        };
    }

    private void ShowCompany(string? name)
    {
        Company.Text = LettersOf(name);
        Company.ToolTip = name;
        AutomationProperties.SetName(Company, name ?? FrameTexts.Program);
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
