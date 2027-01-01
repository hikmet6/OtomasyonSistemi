using System.Windows;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Shell;

/// <summary>What concerns the person at work and not one of their screens: the computer they are at, and the ways out.</summary>
internal sealed partial class PersonMenu : ContextMenu
{
    public PersonMenu() => InitializeComponent();

    public event Action? SwitchUserRequested;

    public event Action? SettingsRequested;

    public event Action? SignOutRequested;

    /// <summary>Null as long as the server has not said that it knows this computer.</summary>
    public void ShowDevice(string? line)
    {
        DeviceLine.Text = line;
        Device.Visibility = BelowDevice.Visibility = line is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSwitchUser(object sender, RoutedEventArgs e) => SwitchUserRequested?.Invoke();

    private void OnSettings(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();

    private void OnSignOut(object sender, RoutedEventArgs e) => SignOutRequested?.Invoke();
}
