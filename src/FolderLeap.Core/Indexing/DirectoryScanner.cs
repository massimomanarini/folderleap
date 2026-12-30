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
/// Walks a root and collects names. It never opens a file, never follows links or junctions
/// (so cycles are impossible) and never writes anything.
/// Order of the result: all the entries of a folder together, sorted by name, each folder after its parent.
/// </summary>
public sealed class DirectoryScanner(IDirectoryLister lister, NameFilter filter, TimeProvider? timeProvider = null)
{
    static readonly Comparison<DirectoryItem> ByName = static (a, b) =>
    {
        int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
    };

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
        int capacity = previous?.Count ?? 0;
        var names = new List<string>(capacity);
        var parents = new List<int>(capacity);
        var isDir = new List<bool>(capacity);
        int failed = 0, carried = 0, denied = 0;

        if (!RootExists(rootPath)) return Unavailable(watch, "NotFound");

        var pending = new Stack<(string Path, int Id)>();
        var items = new List<DirectoryItem>();
        var subfolders = new List<(string Path, int Id)>();
        pending.Push((rootPath, -1));
        while (pending.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            items.Clear();
            try
            {
                foreach (var item in lister.List(folder.Path))
                    if (!filter.IsExcluded(item.Name)) items.Add(item);
            }
            catch (DirectoryNotFoundException) when (folder.Id >= 0)
            {
                continue;                       // removed while scanning: it has no content any more
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException && folder.Id >= 0)
            {
                denied++;                       // not ours to see: keep the folder, drop what was known inside
                continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // The root itself failed, or it went away in the meantime: the whole scan is void.
                if (folder.Id < 0 || !RootExists(rootPath)) return Unavailable(watch, e.GetType().Name);
                failed++;
                if (previous is not null && CarryOver(previous, folder.Id, names, parents, isDir)) carried++;
                continue;
            }

            items.Sort(ByName);
            subfolders.Clear();
            foreach (var item in items)
            {
                int id = names.Count;
                names.Add(item.Name);
                parents.Add(folder.Id);
                isDir.Add(item.IsDirectory);
                if (item.IsDirectory && !item.IsLink) subfolders.Add((Path.Combine(folder.Path, item.Name), id));
            }
            for (int i = subfolders.Count - 1; i >= 0; i--) pending.Push(subfolders[i]);
        }

        var snapshot = new RootSnapshot(rootPath, _time.GetUtcNow().UtcDateTime, names.ToArray(), parents.ToArray(), isDir.ToArray());
        return new ScanResult(ScanStatus.Completed, snapshot, failed, carried, denied, watch.Elapsed, null);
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
        items.Sort(ByName);
        return items;
    }

    bool RootExists(string rootPath)
    {
        try
        {
            return lister.DirectoryExists(rootPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static ScanResult Unavailable(Stopwatch watch, string errorKind) =>
        new(ScanStatus.RootUnavailable, null, 0, 0, 0, watch.Elapsed, errorKind);

    /// <summary>Copies what the previous snapshot had under the folder that is entry <paramref name="id"/> now.</summary>
    static bool CarryOver(RootSnapshot previous, int id, List<string> names, List<int> parents, List<bool> isDir)
    {
        var path = new List<string>();
        for (int e = id; e >= 0; e = parents[e]) path.Add(names[e]);
        path.Reverse();
        int oldId = previous.Find(path);
        if (oldId < 0 || !previous.IsDirectory(oldId)) return false;

        var pending = new Stack<(int OldId, int NewId)>();
        var subfolders = new List<(int OldId, int NewId)>();
        pending.Push((oldId, id));
        while (pending.TryPop(out var folder))
        {
            subfolders.Clear();
            foreach (int child in previous.Children(folder.OldId))
            {
                int newId = names.Count;
                names.Add(previous.GetName(child));
                parents.Add(folder.NewId);
                isDir.Add(previous.IsDirectory(child));
                if (previous.IsDirectory(child)) subfolders.Add((child, newId));
            }
            for (int i = subfolders.Count - 1; i >= 0; i--) pending.Push(subfolders[i]);
        }
        return true;
    }
}
