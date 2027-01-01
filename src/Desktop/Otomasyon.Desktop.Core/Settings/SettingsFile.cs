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
/// can read stops nobody either, since everything in it can be given anew. One that only cannot be opened may be in order, and is never written over.
/// </summary>
internal sealed class SettingsFile(string folder, ILogger logger)
{
    public const string Name = "ayarlar.json";

    /// <summary>Behind the name of a file that could not be read.</summary>
    public const string Broken = ".bozuk";

    /// <summary>A file that is held shut is tried for a second: a virus scanner or a backup lets go of it soon.</summary>
    private const int Tries = 20;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string path = Path.Combine(folder, Name);

    /// <summary>There is a file that could not be opened at the start: nobody here knows what stands in it.</summary>
    private bool unseen;

    public SettingsContent Read()
    {
        try
        {
            if (!File.Exists(path))
            {
                return new SettingsContent();
            }

            using var stream = Open();
            if (JsonSerializer.Deserialize<SettingsContent>(stream, Format) is { } content)
            {
                return content;
            }
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "The settings cannot be read.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            unseen = true;
            logger.LogWarning(exception, "The settings cannot be opened; the program goes on without them.");
            return new SettingsContent();
        }

        SetAside();
        return new SettingsContent();
    }

    public void Write(SettingsContent content)
    {
        unseen = unseen && File.Exists(path) && !SetAside();
        if (unseen)
        {
            // What is new lasts until the program ends. Better that than to lose all there was.
            return;
        }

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

    private FileStream Open()
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                // Somebody else may have it open to write in it or to delete it: that is no reason not to read it.
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && tries < Tries)
            {
                Thread.Sleep(Pause);
            }
        }
    }

    private bool SetAside()
    {
        try
        {
            File.Move(path, path + Broken, overwrite: true);
            logger.LogWarning("The settings that cannot be read are set aside as {File}; the program goes on without them.", Name + Broken);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The settings that cannot be read cannot be set aside either.");
            return false;
        }
    }
}
