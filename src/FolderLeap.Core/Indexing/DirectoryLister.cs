using System.IO.Enumeration;

namespace FolderLeap.Core;

/// <summary>One entry of a folder, as needed by the scan: the name and two flags, nothing else.</summary>
public readonly record struct DirectoryItem(string Name, bool IsDirectory, bool IsLink);

/// <summary>
/// Reads the names inside a folder. The scan goes through this interface so that tests can
/// simulate failures; the real implementation is <see cref="FileSystemLister"/>.
/// </summary>
public interface IDirectoryLister
{
    bool DirectoryExists(string path);

    /// <summary>
    /// Names directly inside <paramref name="path"/>. Throws <see cref="DirectoryNotFoundException"/>,
    /// <see cref="UnauthorizedAccessException"/> or <see cref="IOException"/> when the folder cannot be read.
    /// </summary>
    IEnumerable<DirectoryItem> List(string path);
}

/// <summary>What kind of drive a folder is on, as the system reports it: for example "Fixed" and "NTFS".</summary>
public sealed record VolumeFacts(string DriveType, string Format);

/// <summary>
/// A lister that can also say what kind of drive a folder is on. Asking can block like any other call
/// to a drive: it is done only on the thread that reads folders, which can be left behind.
/// </summary>
public interface IVolumeInfo
{
    /// <summary>Null when it cannot be known.</summary>
    VolumeFacts? Describe(string path);
}

/// <summary>
/// Lists folders through the file system enumeration API. It only reads directory entries:
/// no file is ever opened, so nothing is downloaded from a cloud archive.
/// </summary>
public sealed class FileSystemLister : IDirectoryLister, IVolumeInfo
{
    public VolumeFacts? Describe(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;
            if (root.StartsWith(@"\\", StringComparison.Ordinal)) return new VolumeFacts(nameof(DriveType.Network), "");
            var drive = new DriveInfo(root);
            return new VolumeFacts(drive.DriveType.ToString(), drive.DriveFormat);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0,               // hidden and system entries are handled by the name filter
        IgnoreInaccessible = false,         // errors must reach the scanner, which decides what to keep
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public static FileSystemLister Instance { get; } = new();

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public IEnumerable<DirectoryItem> List(string path) =>
        new FileSystemEnumerable<DirectoryItem>(
            path,
            static (ref FileSystemEntry entry) => new DirectoryItem(
                entry.FileName.ToString(),
                entry.IsDirectory,
                (entry.Attributes & FileAttributes.ReparsePoint) != 0),
            Options);
}
