using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using Otomasyon.Desktop.Update;

using Velopack.Locators;
using Velopack.Logging;

namespace Otomasyon.Desktop.Tests.Update;

/// <summary>An installed copy of the program in a folder of its own, and a server that offers it packages signed with a key made for this test.</summary>
internal sealed class UpdateTrial : IDisposable
{
    public const string Installed = "2027.101.900";
    public const string Newer = "2027.101.903";
    public const string Older = "2026.1231.2359";

    private readonly TempFolder _folder = new();
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly List<ProgramUpdates> _programs = [];

    public UpdateTrial()
    {
        Directory.CreateDirectory(Packages);
        File.WriteAllText(Updater, UpdaterOf(Installed));
        Key = FeedKey.FromPem(_signer.ExportSubjectPublicKeyInfoPem());
    }

    public FeedServer Server { get; } = new();

    public FeedKey Key { get; }

    public string Packages => _folder.Of("packages");

    public string Updater => _folder.Of("Update.exe");

    /// <summary>The updaters that were started, each with its arguments.</summary>
    public ConcurrentQueue<string[]> Started { get; } = new();

    public LogLines Log { get; } = new();

    /// <summary>Each start of the program, the newest last.</summary>
    public IReadOnlyList<ProgramUpdates> Programs => _programs;

    public static string NameOf(string version) => $"OtomasyonDeneme-{version}-full.nupkg";

    /// <summary>The file of a version's package on this computer.</summary>
    public string Stored(string version) => Path.Combine(Packages, NameOf(version));

    /// <summary>The server now has this version and no other, as after a release or a way back.</summary>
    /// <param name="version">The version.</param>
    /// <param name="name">Another name for the package in the feed.</param>
    /// <param name="sha256">Another checksum in the feed.</param>
    /// <param name="size">Another size in the feed.</param>
    /// <param name="id">Another package id in the feed.</param>
    public byte[] Offer(string version, string? name = null, string? sha256 = null, long? size = null, string id = "OtomasyonDeneme")
    {
        var package = Package(version);
        Server.Files.Clear();
        Server.Files[NameOf(version)] = package;
        OfferFeed(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Assets = new[]
            {
                new
                {
                    PackageId = id,
                    Version = version,
                    Type = "Full",
                    FileName = name ?? NameOf(version),
                    SHA1 = Convert.ToHexString(SHA1.HashData(package)),
                    SHA256 = sha256 ?? Convert.ToHexString(SHA256.HashData(package)),
                    Size = size ?? package.Length,
                },
            },
        }));
        return package;
    }

    /// <summary>What Velopack looks for in a package: a manifest and the updater that belongs to it. And some content, so that it takes a few reads.</summary>
    private static byte[] Package(string version)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create))
        {
            Write(zip, "OtomasyonDeneme.nuspec", Encoding.UTF8.GetBytes(
                $"<package><metadata><id>OtomasyonDeneme</id><version>{version}</version><authors>-</authors><description>-</description></metadata></package>"));
            Write(zip, "lib/app/Squirrel.exe", Encoding.UTF8.GetBytes(UpdaterOf(version)));
            Write(zip, "lib/app/icerik.bin", RandomNumberGenerator.GetBytes(1_300_000));
        }

        return bytes.ToArray();

        static void Write(ZipArchive zip, string name, byte[] content)
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(content);
        }
    }

    public static string UpdaterOf(string version) => $"the updater of {version}";

    public void OfferFeed(byte[] feed)
    {
        Server.Files["releases.win.json"] = feed;
        Server.Files["releases.win.json.sig"] = _signer.SignData(feed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    /// <summary>Starts the program as far as updates go. Twice for one trial is a second start of the same copy.</summary>
    public ProgramUpdates Start(string installed = Installed, Uri? server = null)
    {
        var program = new ProgramUpdates(server ?? Server.Address, Key, LocatorFor(installed), Log);
        _programs.Add(program);
        return program;
    }

    public IVelopackLocator LocatorFor(string? installed) => new Locator(this, installed);

    public void Dispose()
    {
        _programs.ForEach(program => program.Dispose());
        Server.Dispose();
        _signer.Dispose();
        _folder.Dispose();
    }

    private sealed class Locator(UpdateTrial trial, string? installed)
        : TestVelopackLocator("OtomasyonDeneme", installed ?? "0.0.0", trial.Packages, appDir: null, trial._folder.Path, trial.Updater, "win")
    {
        public override Velopack.SemanticVersion? CurrentlyInstalledVersion => installed is null ? null : base.CurrentlyInstalledVersion;

        public override IProcessImpl Process { get; } = new Processes(trial);
    }

    private sealed class Processes(UpdateTrial trial) : IProcessImpl
    {
        public string GetCurrentProcessPath() => Environment.ProcessPath!;

        public uint GetCurrentProcessId() => (uint)Environment.ProcessId;

        public void StartProcess(string exePath, IEnumerable<string> args, string workDir, bool showWindow) => trial.Started.Enqueue([exePath, .. args]);

        public void Exit(int exitCode) => throw new InvalidOperationException("The program ends itself.");
    }

    internal sealed class LogLines : ILogger<ProgramUpdates>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{logLevel}: {formatter(state, exception)}");
    }
}
