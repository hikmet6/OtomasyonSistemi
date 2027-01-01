using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.SignIn;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.Settings;

/// <summary>The names the sign-in offers on this computer.</summary>
internal sealed class PeopleSection : UserControl
{
    private readonly DesktopCore core;
    private readonly StackPanel rows = new();

    public PeopleSection(DesktopCore core)
    {
        this.core = core;
        Content = new StackPanel
        {
            Children = { new TextBlock { Text = ProgramTexts.PeopleText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) }, rows },
        };
        Fill();
    }

    private void Fill()
    {
        rows.Children.Clear();
        var people = Person.Known(core);
        foreach (var person in people)
        {
            rows.Children.Add(Row(person));
        }

        if (people.Count == 0)
        {
            rows.Children.Add(Quiet(ProgramTexts.NobodyKnown));
        }
    }

    private DockPanel Row(Person person)
    {
        var row = new DockPanel { MinHeight = 32 };
        // Whose workspace is open stands in the list of the sign-in in any case.
        FrameworkElement end = person.Open is null ? RemoveButton(person.Name) : Quiet(ProgramTexts.WorkspaceOpen);
        DockPanel.SetDock(end, Dock.Right);
        row.Children.Add(end);
        row.Children.Add(new TextBlock
        {
            Text = person.Name, ToolTip = person.Name, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }

    private Button RemoveButton(string name)
    {
        var button = new Button { Content = Icons.Material.Filled.PersonRemove, ToolTip = ProgramTexts.RemoveName };
        button.SetResourceReference(StyleProperty, "IconButton");
        AutomationProperties.SetName(button, ProgramTexts.Of(name, ProgramTexts.RemoveName));
        button.Click += (_, _) =>
        {
            core.Settings.Forget(name);
            Fill();
        };
        return button;
    }

    private static TextBlock Quiet(string text)
    {
        var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(StyleProperty, "QuietText");
        return block;
    }
}
