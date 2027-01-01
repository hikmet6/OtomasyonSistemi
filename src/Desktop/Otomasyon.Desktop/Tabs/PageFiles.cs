using System.IO;
using System.Reflection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The files of the page, out of the program itself. An address is looked up in the list the project file made and is never turned into a path, so
/// neither ".." nor a drive letter reaches a file of the computer.
/// </summary>
internal sealed class PageFiles : IFileProvider
{
    private const string Prefix = "page/";
    private static readonly Assembly Program = typeof(PageFiles).Assembly;

    /// <summary>Every address that has a file.</summary>
    public static readonly IReadOnlySet<string> Addresses = Program.GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(name => name[Prefix.Length..])
        .ToHashSet(StringComparer.Ordinal);

    public IFileInfo GetFileInfo(string subpath) => Addresses.Contains(subpath) ? new PageFile(subpath) : new NotFoundFileInfo(subpath);

    public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;

    public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

    private sealed class PageFile(string address) : IFileInfo
    {
        public bool Exists => true;

        public bool IsDirectory => false;

        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;

        public string Name => Path.GetFileName(address);

        public string? PhysicalPath => null;

        public long Length
        {
            get
            {
                using var file = CreateReadStream();
                return file.Length;
            }
        }

        public Stream CreateReadStream() => Program.GetManifestResourceStream(Prefix + address)!;
    }
}
