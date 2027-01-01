using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Desktop.Core.Settings;

/// <summary>
/// What the program remembers from one start to the next, in one file of its data folder (ADR 0035): the server, the names that signed in here, and
/// what the screens remember, which a browser keeps itself and the web view of a tab forgets (ADR 0036). Of a person nothing but that, and no
/// password and no token of anybody. Every change is written at once.
/// </summary>
public sealed class DesktopSettings
{
    public const int MostNames = 10;

    /// <summary>As the server compares the names of its users.</summary>
    public static readonly StringComparer SameName = StringComparer.OrdinalIgnoreCase;

    private readonly SettingsFile file;
    private readonly List<string> names;
    private readonly Dictionary<string, Dictionary<string, string>> people = new(SameName);
    private readonly Dictionary<string, string> computer;
    private Uri? server;

    public DesktopSettings(string folder, ILogger<DesktopSettings> logger)
    {
        file = new SettingsFile(folder, logger);
        var content = file.Read();
        if (content.Server is not null && !ServerAddress.TryRead(content.Server, out server, out _))
        {
            logger.LogWarning("The address of the server in the settings is none, or not a safe one; it is asked for again.");
        }

        names = [.. (content.Names ?? []).OfType<string>().Distinct(SameName).Take(MostNames)];
        computer = content.Computer is null ? [] : new(content.Computer);
        foreach (var name in names)
        {
            if (content.People?.FirstOrDefault(person => SameName.Equals(person.Key, name)).Value is { } remembered)
            {
                people[name] = new(remembered);
            }
        }
    }

    /// <summary>Null until somebody gave one.</summary>
    /// <exception cref="ArgumentException">It is none that <see cref="ServerAddress"/> reads: the passwords could go out where anybody can read them.</exception>
    public Uri? Server
    {
        get => server;
        set
        {
            if (value is not null && !ServerAddress.TryRead(value.OriginalString, out value, out var problem))
            {
                throw new ArgumentException(problem, nameof(value));
            }

            server = value;
            Write();
        }
    }

    /// <summary>Who signed in on this computer, the newest first.</summary>
    public IReadOnlyList<string> Names => names;

    /// <summary>Puts a name that signed in first.</summary>
    public void Remember(string name)
    {
        names.RemoveAll(known => SameName.Equals(known, name));
        names.Insert(0, name);
        foreach (var oldest in names.Skip(MostNames).ToList())
        {
            Drop(oldest);
        }

        Write();
    }

    /// <summary>Takes a name off the list, and with it what the screens remember for it.</summary>
    public void Forget(string name)
    {
        Drop(name);
        Write();
    }

    internal string? Recall(string name, string key) =>
        IsOfTheComputer(key) ? computer.GetValueOrDefault(key) : people.GetValueOrDefault(name)?.GetValueOrDefault(key);

    /// <summary>For a name that is not on the list (any more) it lasts until the program ends and is not written.</summary>
    internal void Keep(string name, string key, string text)
    {
        if (IsOfTheComputer(key))
        {
            computer[key] = text;
        }
        else if (people.TryGetValue(name, out var remembered))
        {
            remembered[key] = text;
        }
        else
        {
            people[name] = new() { [key] = text };
        }

        Write();
    }

    /// <summary>The label sheet lies in the printer, whoever prints on it.</summary>
    private static bool IsOfTheComputer(string key) => key == LabelPrintSettings.StorageKey;

    private void Drop(string name)
    {
        names.RemoveAll(known => SameName.Equals(known, name));
        people.Remove(name);
    }

    private void Write() => file.Write(new SettingsContent
    {
        Server = server?.GetLeftPart(UriPartial.Authority),
        Names = names,
        People = names.Where(people.ContainsKey).ToDictionary(name => name, name => (IReadOnlyDictionary<string, string>?)people[name]),
        Computer = computer,
    });
}
