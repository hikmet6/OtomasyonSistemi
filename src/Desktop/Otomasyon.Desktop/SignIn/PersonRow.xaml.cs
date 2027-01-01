using System.Windows.Automation;
using System.Windows.Controls;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.SignIn;

/// <summary>A name to sign in with. Beside it stands the way to be rid of it: its workspace is closed, or it is taken off the list.</summary>
internal sealed partial class PersonRow : UserControl
{
    public PersonRow(Person person)
    {
        InitializeComponent();
        NameText.Text = person.Name;
        NameText.ToolTip = person.Name;
        OpenText.Text = person.Open is { } open ? ProgramTexts.Open(open.Tabs.All.Count) : "";
        AutomationProperties.SetName(Choose, person.Open is null ? person.Name : ProgramTexts.Of(person.Name, OpenText.Text));

        var away = person.Open is null ? ProgramTexts.RemoveName : ProgramTexts.CloseWorkspace;
        Away.Content = person.Open is null ? Icons.Material.Filled.PersonRemove : Icons.Material.Filled.Close;
        Away.ToolTip = away;
        AutomationProperties.SetName(Away, ProgramTexts.Of(person.Name, away));

        Choose.Click += (_, _) => Chosen?.Invoke();
        Away.Click += (_, _) => Left?.Invoke();
    }

    public event Action? Chosen;

    public event Action? Left;

    public void TakeFocus() => Choose.Focus();
}
