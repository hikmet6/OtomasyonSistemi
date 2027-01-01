using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>Stands in for the one half A of slice 05b writes, until both are joined: whose workspace it is, the way to the settings, and what the status line says.</summary>
public sealed partial class WorkspaceView : UserControl
{
    private readonly Button settings = new() { Content = ProgramTexts.Settings };

    public WorkspaceView(DesktopCore core, Workspace workspace, WebEnvironment browser, string version)
    {
        var status = new TextBlock();
        workspace.TabServices.GetRequiredService<StatusLine>().Said += text => status.Text = text;
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        Content = new StackPanel { Children = { new TextBlock { Text = workspace.User.FullName }, settings, status } };
    }

    public event Action? SettingsRequested;

    public void TakeFocus() => settings.Focus();

    public Task CloseAsync() => Task.CompletedTask;
}
