using System.Windows.Input;
using Otomasyon.Desktop.Core.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>What is to be done with the tab whose header was pressed, which gives the tab as the parameter.</summary>
internal sealed class TabCommand(Action<WorkspaceTab> run) : ICommand
{
    /// <summary>Never: it can always be done.</summary>
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => run((WorkspaceTab)parameter!);
}
