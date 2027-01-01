using System.Windows;

namespace Otomasyon.Desktop.Settings;

/// <summary>A part of the settings: its word in the list, and what stands beside the list when it is chosen.</summary>
internal sealed record SettingsSection(string Title, FrameworkElement Content)
{
    /// <summary>The list shows it by this, and a screen reader says it.</summary>
    public override string ToString() => Title;
}
