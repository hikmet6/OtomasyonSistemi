using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Otomasyon.Desktop.Core.People;

namespace Otomasyon.Desktop.Shell;

/// <summary>Who is at work, at the right end of the strip. A press opens their menu.</summary>
internal sealed partial class PersonButton : UserControl
{
    public PersonButton()
    {
        InitializeComponent();
        Menu.PlacementTarget = Opener;
        Menu.Placement = PlacementMode.Custom;
        Menu.CustomPopupPlacementCallback = Below;
        // It is a window of its own, which would stay when the workspace is locked below it.
        IsVisibleChanged += (_, _) => Menu.IsOpen = false;
    }

    internal PersonMenu Menu { get; } = new();

    public void Show(Workspace workspace)
    {
        workspace.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(Workspace.User))
            {
                ShowName(workspace.User.FullName);
            }
        };
        ShowName(workspace.User.FullName);
        workspace.Shell.Changed += () => Menu.ShowDevice(workspace.Shell.DeviceLine);
        Menu.ShowDevice(workspace.Shell.DeviceLine);
    }

    /// <summary>Both end at the same right edge: the button stands in the corner of the window, and the menu is not to hang out of it.</summary>
    internal static CustomPopupPlacement[] Below(Size menu, Size button, Point offset) =>
        [new(new Point(button.Width - menu.Width, button.Height), PopupPrimaryAxis.Horizontal)];

    private void ShowName(string name)
    {
        Person.Text = name;
        // Where there is no room for all of it.
        Opener.ToolTip = name;
        AutomationProperties.SetName(Opener, FrameTexts.PersonMenu(name));
    }

    private void OnOpen(object sender, RoutedEventArgs e) => Menu.IsOpen = true;
}
