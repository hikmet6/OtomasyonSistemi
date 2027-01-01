using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Settings;

namespace Otomasyon.Desktop.SignIn;

/// <summary>Somebody this computer knows.</summary>
/// <param name="Name">As it was signed in with.</param>
/// <param name="Open">What they have open here; null for a name that is only remembered.</param>
internal sealed record Person(string Name, Workspace? Open)
{
    /// <summary>Who has something open stands first, then the remembered names, the newest before the others.</summary>
    public static IReadOnlyList<Person> Known(DesktopCore core)
    {
        var open = core.Workspaces.All.Select(workspace => new Person(workspace.User.UserName, workspace)).ToList();
        var others = core.Settings.Names.Where(name => !open.Any(person => DesktopSettings.SameName.Equals(person.Name, name)));
        return [.. open, .. others.Select(name => new Person(name, null))];
    }
}
