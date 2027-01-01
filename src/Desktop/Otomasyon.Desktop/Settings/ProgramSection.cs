using System.Windows;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Settings;

/// <summary>Which version runs, and where its log is.</summary>
internal sealed class ProgramSection : UserControl
{
    public ProgramSection(string version, Action openLog)
    {
        var log = new Button { Content = ProgramTexts.OpenLog, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        log.Click += (_, _) => openLog();
        Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = ProgramTexts.Version(version), Margin = new Thickness(0, 0, 0, 16) },
                new TextBlock { Text = ProgramTexts.LogText, TextWrapping = TextWrapping.Wrap },
                log,
            },
        };
    }
}
