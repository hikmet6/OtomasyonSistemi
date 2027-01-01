using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Core.Settings;

/// <summary>The settings as they stand in the file, where anything may be missing.</summary>
internal sealed class SettingsContent
{
    public string? Server { get; init; }

    public IReadOnlyList<string?>? Names { get; init; }

    /// <summary>By name, what the screens remember of that person.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>?>? People { get; init; }

    /// <summary>What the screens remember of this computer.</summary>
    public IReadOnlyDictionary<string, string>? Computer { get; init; }
}

/// <summary>
/// The file of the settings. A program or a computer that stops in the middle leaves the old file or the new one, never half of one; a file nobody
/// can read stops nobody either, since everything in it can be given anew.
/// </summary>
internal sealed class SettingsFile(string folder, ILogger logger)
{
    public const string Name = "ayarlar.json";

    /// <summary>Behind the name of a file that could not be read.</summary>
    public const string Broken = ".bozuk";

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string path = Path.Combine(folder, Name);

    public SettingsContent Read()
    {
        try
        {
            if (!File.Exists(path))
            {
                return new SettingsContent();
            }

            using var stream = File.OpenRead(path);
            if (JsonSerializer.Deserialize<SettingsContent>(stream, Format) is { } content)
            {
                return content;
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The settings cannot be read.");
        }

        SetAside();
        return new SettingsContent();
    }

    public void Write(SettingsContent content)
    {
        var unfinished = path + ".yeni";
        try
        {
            Directory.CreateDirectory(folder);
            using (var stream = File.Create(unfinished))
            {
                JsonSerializer.Serialize(stream, content, Format);
                // On the disk before the name changes hands, or a power cut could leave the new name with nothing in it.
                stream.Flush(flushToDisk: true);
            }

            File.Move(unfinished, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The settings cannot be written; they last until the program ends.");
        }
    }

    private void SetAside()
    {
        try
        {
            File.Move(path, path + Broken, overwrite: true);
            logger.LogWarning("The settings that cannot be read are set aside as {File}; the program goes on without them.", Name + Broken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The settings that cannot be read cannot be set aside either.");
        }
    }
}
