using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Otomasyon.Desktop.Start;

/// <summary>
/// A folder by what the disk calls it, not by its name: that can be written in other letters, short ("VERIKL~1"), with a detour or through a link, and it is
/// one folder all the same.
/// </summary>
internal static partial class FolderIdentity
{
    private const uint ShareWithAll = 7;
    private const uint OpenExisting = 3;
    private const uint AlsoFolders = 0x02000000;

    /// <summary>The folder has to be there: <see cref="DataFolder.Prepare"/> makes it.</summary>
    public static string Of(string folder)
    {
        using var handle = CreateFile(folder, access: 0, ShareWithAll, security: 0, OpenExisting, AlsoFolders, template: 0);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var information))
        {
            throw new Win32Exception();
        }

        return $"{information.Volume:x8}{information.IndexHigh:x8}{information.IndexLow:x8}";
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    /// <summary>Packed: the times are two halves each to Windows, so no gap stands before them.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct FileInformation
    {
        public readonly uint Attributes;
        public readonly long Created;
        public readonly long Read;
        public readonly long Written;
        public readonly uint Volume;
        public readonly uint SizeHigh;
        public readonly uint SizeLow;
        public readonly uint Links;
        public readonly uint IndexHigh;
        public readonly uint IndexLow;
    }
}
