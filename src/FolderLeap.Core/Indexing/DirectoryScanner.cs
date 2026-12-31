using System.Diagnostics;

namespace FolderLeap.Core;

public enum ScanStatus
{
    Completed,
    /// <summary>The root could not be read, at the start or while scanning. There is no snapshot.</summary>
    RootUnavailable,
}

/// <summary>Outcome of one scan of one root.</summary>
/// <param name="Snapshot">The entries found; null when the root is unavailable.</param>
/// <param name="FailedDirectories">Folders that could not be read because of an I/O error.</param>
/// <param name="CarriedOverDirectories">Failed folders whose previous content was kept.</param>
/// <param name="DeniedDirectories">Folders the user may not read: listed, but empty.</param>
/// <param name="ErrorKind">Type of the error that made the root unavailable. Never a path or a name.</param>
public sealed record ScanResult(
    ScanStatus Status,
    RootSnapshot? Snapshot,
    int FailedDirectories,
    int CarriedOverDirectories,
    int DeniedDirectories,
    TimeSpan Duration,
    string? ErrorKind);

/// <summary>
/// One complete scan of a root, from nothing: the simple way to use <see cref="TreeWalk"/>. It never
/// opens a file, never follows links or junctions (so cycles are impossible) and never writes anything.
/// Order of the result: all the entries of a folder together, sorted by name, each folder after its parent.
/// </summary>
public sealed class DirectoryScanner(IDirectoryLister lister, NameFilter filter, TimeProvider? timeProvider = null, WalkOptions? options = null)
{
    readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public DirectoryScanner() : this(FileSystemLister.Instance, NameFilter.None)
    {
    }

    /// <summary>
    /// Scans <paramref name="rootPath"/>. When a folder fails with an I/O error and
    /// <paramref name="previous"/> knows that folder, its previous content is carried over.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ScanResult Scan(string rootPath, RootSnapshot? previous = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(rootPath);
        var watch = Stopwatch.StartNew();
        var tree = new FolderTree();
        var walk = new TreeWalk(lister, filter, rootPath, tree, previous is null ? null : ArchiveIndex.FromSnapshot("previous", previous), options);
        walk.Enqueue(FolderTree.Root);
        switch (walk.Run(ct))
        {
            case WalkEnd.Cancelled:
                throw new OperationCanceledException(ct);
            case WalkEnd.Completed:
                var snapshot = tree.ToSnapshot(rootPath, _time.GetUtcNow().UtcDateTime, out _);
                return new ScanResult(ScanStatus.Completed, snapshot, walk.Failed + walk.TimedOut, walk.CarriedOver, walk.Denied, watch.Elapsed, null);
            default:
                return new ScanResult(ScanStatus.RootUnavailable, null, 0, 0, 0, watch.Elapsed, walk.ErrorKind ?? "Unknown");
        }
    }

    /// <summary>
    /// Reads one folder now, for showing its content: filtered and sorted like a scan.
    /// Errors are not caught.
    /// </summary>
    public List<DirectoryItem> ListFolder(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var items = new List<DirectoryItem>();
        foreach (var item in lister.List(path))
            if (!filter.IsExcluded(item.Name)) items.Add(item);
        items.Sort(FolderTree.ByName);
        return items;
    }
}
