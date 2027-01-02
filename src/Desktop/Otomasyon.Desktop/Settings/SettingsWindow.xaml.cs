using System.Windows;
using System.Windows.Input;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Update;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Settings;

/// <summary>What is set for this computer, in sections.</summary>
internal sealed partial class SettingsWindow : Window
{
    private readonly ServerForm server;
    private readonly ProgramSection program;

    /// <param name="questions">Asked over this window.</param>
    /// <param name="openLog">Shows the folder of the log.</param>
    public SettingsWindow(DesktopCore core, Questions questions, string version, UpdateWatch updates, Action openLog)
    {
        InitializeComponent();
        program = new ProgramSection(version, updates, openLog);
        server = new ServerForm(core.ServerCheck, core.Settings.Server, canCancel: false);
        server.Found += address =>
        {
            NewServer = address;
            Close();
        };
        var people = new PeopleSection(core);
        people.KeyboardLost += () => Sections.Focus();
        foreach (var section in new SettingsSection[]
        {
            new(ProgramTexts.Server, server),
            new(ProgramTexts.People, people),
            new(ProgramTexts.ThisComputer, new ComputerSection(core.SignIn, questions)),
            new(ProgramTexts.Program, program),
        })
        {
            Sections.Items.Add(section);
        }

        Sections.SelectionChanged += (_, _) => Show((SettingsSection)Sections.SelectedItem);
        Sections.SelectedIndex = 0;
        FocusManager.SetFocusedElement(this, Sections);
    }

    /// <summary>The server to work with from now on; null when it stays. Whoever opened this window changes it, after the questions that come before.</summary>
    public Uri? NewServer { get; private set; }

    protected override void OnClosed(EventArgs e)
    {
        server.Leave();
        program.Leave();
        base.OnClosed(e);
    }

    private void Show(SettingsSection section)
    {
        Heading.Text = section.Title;
        Place.Child = section.Content;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
