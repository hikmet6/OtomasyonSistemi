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

    /// <summary>The name with the keyboard is gone, and there is no other that could go.</summary>
    public event Action? KeyboardLost;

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
            var place = rows.Children.IndexOf((UIElement)button.Parent);
            core.Settings.Forget(name);
            Fill();
            PassKeyboard(place);
        };
        return button;
    }

    /// <summary>To the name that stands where the last one stood, or to the one above it.</summary>
    private void PassKeyboard(int place)
    {
        // The rows are new and cannot take it before.
        UpdateLayout();
        var buttons = rows.Children.OfType<Panel>().Select((row, index) => (Button: row.Children.OfType<Button>().FirstOrDefault(), index)).Where(row => row.Button is not null).ToList();
        if (buttons.Count == 0)
        {
            KeyboardLost?.Invoke();
            return;
        }

        (buttons.Find(row => row.index >= place).Button ?? buttons[^1].Button)!.Focus();
    }

    private static TextBlock Quiet(string text)
    {
        var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(StyleProperty, "QuietText");
        return block;
    }
}
