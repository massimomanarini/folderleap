namespace FolderLeap.Core;

/// <summary>Limits of a walk. The defaults are the ones the program uses.</summary>
public sealed class WalkOptions
{
    /// <summary>
    /// A folder that delivers no entry for this long is skipped. A huge folder that keeps delivering
    /// entries is not affected, however long it takes.
    /// </summary>
    public TimeSpan FolderTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Folders deeper than this are not entered. It stops structures that never end, such as a cloud
    /// shortcut that leads back to a folder above it and is not marked as a link.
    /// </summary>
    public int MaxDepth { get; set; } = 100;

    /// <summary>The walk stops adding folders when an archive reaches this many entries.</summary>
    public int MaxEntries { get; set; } = 5_000_000;

    /// <summary>
    /// A call to the file system that never returns cannot be cancelled: its thread is left behind.
    /// With this many threads left behind for one archive, nothing more is read from it until one returns.
    /// </summary>
    public int MaxBlockedReaders { get; set; } = 3;

    /// <summary>How often the supervising thread looks at the walk.</summary>
    public TimeSpan Tick { get; set; } = TimeSpan.FromMilliseconds(200);
}

/// <summary>The threads left behind in calls that did not return, for one archive.</summary>
public sealed class BlockedReaders
{
    readonly List<Thread> _threads = [];

    /// <summary>Threads still inside a call that has not returned.</summary>
    public int Count
    {
        get
        {
            lock (_threads)
            {
                _threads.RemoveAll(t => !t.IsAlive);
                return _threads.Count;
            }
        }
    }

    internal void Add(Thread thread)
    {
        lock (_threads) _threads.Add(thread);
    }
}

public enum WalkEnd
{
    /// <summary>Every folder was read, skipped or given up as described by the counters.</summary>
    Completed,
    /// <summary>The root could not be read, at the start or while walking.</summary>
    RootUnavailable,
    Cancelled,
    /// <summary>Too many calls to the file system are not returning: nothing more can be read for now.</summary>
    NotAnswering,
    /// <summary>An unexpected error in the program itself.</summary>
    Failed,
}

/// <summary>
/// Reads folders into a <see cref="FolderTree"/>, the ones closest to the root first. It never opens a
/// file, never follows links or junctions and never writes anything.
///
/// The reading happens on a separate low-priority thread, watched by the thread that calls
/// <see cref="Run"/>. When a folder stops answering, that thread is left behind (a blocked call cannot be
/// cancelled), the folder is skipped and a new thread goes on with the rest. Whatever a thread left
/// behind delivers later is discarded.
/// </summary>
public sealed class TreeWalk
{
    const int NoFolder = -1, RootCheck = -2;

    readonly IDirectoryLister _lister;
    readonly NameFilter _filter;
    readonly string _rootPath;
    readonly FolderTree _tree;
    readonly ArchiveIndex? _carryFrom;
    readonly WalkOptions _options;
    readonly BlockedReaders _blocked;
    readonly bool _update;
    readonly Lock _gate = new();
    readonly Queue<int> _queue = new();
    readonly HashSet<int> _queued = [];
    readonly HashSet<int> _failed = [];
    readonly HashSet<int> _timedOut = [];
    readonly HashSet<int> _carried = [];
    readonly Dictionary<string, int> _errorKinds = new(StringComparer.Ordinal);
    readonly ManualResetEventSlim _wake = new(false);
    readonly List<int> _toWalk = [];
    readonly HashSet<int> _deep = [];
    CancellationToken _ct;
    int _epoch;
    int _current = NoFolder;
    long _heartbeat;
    WalkEnd? _end;
    bool _retried;
    int _extraFolders;

    /// <param name="tree">The tree to fill or to change. Call <see cref="Enqueue"/> for the folders to read.</param>
    /// <param name="carryFrom">An older complete index: a folder that fails keeps the content it had there.</param>
    /// <param name="update">
    /// True when the tree is a complete index and only some folders are read again: then a failure leaves
    /// a folder as it is, a folder that is gone is removed by reading its parent, and a root that looks
    /// empty is not believed.
    /// </param>
    public TreeWalk(IDirectoryLister lister, NameFilter filter, string rootPath, FolderTree tree,
        ArchiveIndex? carryFrom = null, WalkOptions? options = null, BlockedReaders? blocked = null, bool update = false)
    {
        ArgumentNullException.ThrowIfNull(lister);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentException.ThrowIfNullOrEmpty(rootPath);
        ArgumentNullException.ThrowIfNull(tree);
        _lister = lister;
        _filter = filter;
        _rootPath = rootPath;
        _tree = tree;
        _carryFrom = carryFrom;
        _options = options ?? new WalkOptions();
        _blocked = blocked ?? new BlockedReaders();
        _update = update;
        if (!update)
            foreach (int folder in tree.SkippedFolders()) _failed.Add(folder);      // given up in an earlier session
    }

    /// <summary>Hold this while reading the tree from <c>onTick</c>.</summary>
    public Lock Gate => _gate;

    public FolderTree Tree => _tree;

    // The values below are final after Run returned; during the walk read them with Gate held.

    public int FoldersRead { get; private set; }
    public int Added { get; private set; }
    public int Removed { get; private set; }
    /// <summary>Folders the user may not read: listed, but empty.</summary>
    public int Denied { get; private set; }
    /// <summary>Folders not entered because they are deeper than the limit.</summary>
    public int TooDeep { get; private set; }
    /// <summary>The archive has more entries than the limit: the rest was not read.</summary>
    public bool LimitReached { get; private set; }
    /// <summary>During an update: the root listed nothing although the index has entries. Nothing was changed.</summary>
    public bool RootFoundEmpty { get; private set; }
    /// <summary>Type of the error that made the root unavailable or the walk fail. Never a path or a name.</summary>
    public string? ErrorKind { get; private set; }
    /// <summary>What kind of drive the root is on, when the lister can say and this is not an update of single folders.</summary>
    public VolumeFacts? Volume { get; private set; }
    /// <summary>During an update: folders to read with every folder known below them, because another folder may have taken their name.</summary>
    public void EnqueueDeep(int folder)
    {
        lock (_gate) _deep.Add(folder);
        Enqueue(folder);
    }

    /// <summary>Folders that could not be read because of an error.</summary>
    public int Failed => _failed.Count;
    /// <summary>Folders skipped because they did not answer in time.</summary>
    public int TimedOut => _timedOut.Count;
    /// <summary>Folders that could not be read and kept the content of the older index.</summary>
    public int CarriedOver => _carried.Count;

    /// <summary>Error types met while reading folders, with how many times. Never paths or names.</summary>
    public IReadOnlyDictionary<string, int> ErrorKinds => _errorKinds;

    /// <summary>Adds a folder to read. During an update, the folder is read even though its content is known.</summary>
    public void Enqueue(int folder)
    {
        lock (_gate)
            if (_queued.Add(folder)) _queue.Enqueue(folder);
    }

    /// <summary>
    /// During an update: after a requested folder, also read the folders already known inside it, level by
    /// level, until this many more folders have been read.
    /// </summary>
    public int ExtraFolders
    {
        get => _extraFolders;
        set => _extraFolders = value;
    }

    /// <summary>Walks until there is nothing left to read. Blocks the calling thread, which only supervises.</summary>
    /// <param name="onTick">Called on the calling thread a few times a second, with no lock held.</param>
    public WalkEnd Run(CancellationToken ct = default, Action? onTick = null)
    {
        _ct = ct;
        if (_blocked.Count >= _options.MaxBlockedReaders) return WalkEnd.NotAnswering;
        Thread walker = StartWalker();
        long timeout = Math.Max(1, (long)_options.FolderTimeout.TotalMilliseconds);
        while (true)
        {
            _wake.Wait(_options.Tick);
            bool restart = false;
            lock (_gate)
            {
                if (_end is not null) break;
                if (ct.IsCancellationRequested)
                {
                    Abandon(walker);
                    _end = WalkEnd.Cancelled;
                    break;
                }
                if (_current != NoFolder && Environment.TickCount64 - Volatile.Read(ref _heartbeat) > timeout)
                {
                    int stuck = _current;
                    Abandon(walker);
                    Count("Timeout");
                    if (stuck == RootCheck || stuck == FolderTree.Root)
                    {
                        ErrorKind = "Timeout";
                        _end = WalkEnd.RootUnavailable;
                        break;
                    }
                    _timedOut.Add(stuck);
                    _failed.Remove(stuck);
                    GiveUpOn(stuck);
                    if (_blocked.Count >= _options.MaxBlockedReaders)
                    {
                        // While trying the failed folders once more this only ends the attempts: the rest is done.
                        _end = _retried ? WalkEnd.Completed : WalkEnd.NotAnswering;
                        break;
                    }
                    restart = true;
                }
            }
            if (restart) walker = StartWalker();
            onTick?.Invoke();
        }
        return _end.Value;
    }

    /// <summary>Call with the gate held. The thread may be inside a call that never returns.</summary>
    void Abandon(Thread walker)
    {
        _epoch++;
        _current = NoFolder;
        _blocked.Add(walker);
    }

    Thread StartWalker()
    {
        int epoch;
        lock (_gate) epoch = _epoch;
        Volatile.Write(ref _heartbeat, Environment.TickCount64);
        var thread = new Thread(() => Walk(epoch))
        {
            IsBackground = true,            // never keeps the program alive
            Priority = ThreadPriority.BelowNormal,
            Name = "FolderLeap reader",
        };
        thread.Start();
        return thread;
    }

    void Beat() => Volatile.Write(ref _heartbeat, Environment.TickCount64);

    void Walk(int epoch)
    {
        try
        {
            lock (_gate)
            {
                if (epoch != _epoch) return;
                _current = RootCheck;
            }
            Beat();
            bool rootThere = RootExists();
            VolumeFacts? volume = null;
            if (rootThere && !_update && _lister is IVolumeInfo info)
            {
                Beat();
                try { volume = info.Describe(_rootPath); }
                catch (Exception e) when (e is not OutOfMemoryException) { }
            }
            lock (_gate)
            {
                if (epoch != _epoch) return;
                Volume = volume;
                _current = NoFolder;
                if (!rootThere)
                {
                    ErrorKind ??= "NotFound";
                    Finish(WalkEnd.RootUnavailable);
                    return;
                }
            }

            var items = new List<DirectoryItem>();
            while (true)
            {
                int folder;
                string path;
                List<string>? rules;
                lock (_gate)
                {
                    if (epoch != _epoch) return;
                    if (_ct.IsCancellationRequested) { Finish(WalkEnd.Cancelled); return; }
                    if (!TryNext(out folder)) { Finish(WalkEnd.Completed); return; }
                    path = _tree.FullPath(_rootPath, folder);
                    rules = _filter.HasFolders ? _filter.RulesInside(_tree.PathNames(folder)) : null;
                    _current = folder;
                }
                Beat();
                items.Clear();
                Exception? error = null;
                bool rootGone = false;
                try
                {
                    foreach (var item in _lister.List(path))
                    {
                        Beat();     // at every entry: a folder that delivers slowly, one entry at a time, is not blocked
                        if (!_filter.IsExcluded(item.Name) && !NameFilter.Matches(rules, item.Name)) items.Add(item);
                    }
                    Beat();
                    items.Sort(FolderTree.ByName);
                    for (int i = items.Count - 1; i > 0; i--)
                        if (FolderTree.CompareNames(items[i - 1].Name, items[i].Name) == 0) items.RemoveAt(i);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    error = e;
                    // Outside the lock: this call can block as well.
                    if (folder != FolderTree.Root && e is not (DirectoryNotFoundException or UnauthorizedAccessException or System.Security.SecurityException))
                    {
                        Beat();
                        rootGone = !RootExists();
                    }
                }
                lock (_gate)
                {
                    if (epoch != _epoch) return;        // left behind: whatever was read is discarded
                    _current = NoFolder;
                    if (error is null) Apply(folder, items);
                    else if (!Fail(folder, error, rootGone)) return;
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            lock (_gate)
            {
                if (epoch != _epoch) return;
                ErrorKind = e.GetType().Name;
                Finish(WalkEnd.Failed);
            }
        }
    }

    void Finish(WalkEnd end)
    {
        _current = NoFolder;
        _end = end;
        _wake.Set();
    }

    /// <summary>The next folder to read, or false when the walk is over. Gate held.</summary>
    bool TryNext(out int folder)
    {
        while (true)
        {
            if (!_queue.TryDequeue(out folder))
            {
                // Everything else is done: try once more the folders that failed. One that did not answer
                // is tried again only when the calls left behind have all returned.
                if (_retried || _update) return false;
                _retried = true;
                foreach (int node in _failed) _queue.Enqueue(node);
                if (_blocked.Count == 0)
                    foreach (int node in _timedOut) _queue.Enqueue(node);
                if (_queue.Count == 0) return false;
                continue;
            }
            if (_tree.IsDead(folder)) continue;
            if (!_tree.IsPending(folder)) return true;      // known content read again: the limits were passed before
            if (_tree.Count >= _options.MaxEntries)
            {
                LimitReached = true;
                _tree.LeaveAsItIs(folder);
                continue;
            }
            if (_tree.DepthOf(folder) > _options.MaxDepth)
            {
                TooDeep++;
                _tree.LeaveAsItIs(folder);
                continue;
            }
            return true;
        }
    }

    void Apply(int folder, List<DirectoryItem> items)
    {
        if (_update && folder == FolderTree.Root && items.Count == 0 && _tree.Count > 0)
        {
            RootFoundEmpty = true;      // a drive that is connected but not populated yet looks like this
            return;
        }
        _failed.Remove(folder);
        _timedOut.Remove(folder);
        _carried.Remove(folder);
        _toWalk.Clear();
        var (added, removed) = _tree.SetChildren(folder, items, _toWalk);
        FoldersRead++;
        Added += added;
        Removed += removed;
        foreach (int child in _toWalk)
        {
            if (_queued.Add(child)) _queue.Enqueue(child);
        }
        if (_deep.Contains(folder))
        {
            foreach (int child in _tree.ChildrenOf(folder))
            {
                if (!_tree.IsDirectory(child) || (!_tree.HasContent(child) && !_tree.IsPending(child))) continue;
                _deep.Add(child);
                if (_queued.Add(child)) _queue.Enqueue(child);
            }
        }
        if (_update && _extraFolders > 0)
        {
            foreach (int child in _tree.ChildrenOf(folder))
            {
                if (_extraFolders <= 0) break;
                if (!_tree.IsDirectory(child) || !_queued.Add(child)) continue;
                // A folder known to be empty may be a link, which is never entered: skip it unless it is new.
                if (!_tree.HasContent(child) && !_tree.IsPending(child)) { _queued.Remove(child); continue; }
                _queue.Enqueue(child);
                _extraFolders--;
            }
        }
    }

    /// <summary>Records a folder that could not be read. Returns false when the walk is over. Gate held.</summary>
    bool Fail(int folder, Exception error, bool rootGone)
    {
        bool root = folder == FolderTree.Root;
        if (error is DirectoryNotFoundException && !root)
        {
            if (_update)
            {
                // Removed: reading the folder above takes it out of the index, with the checks of an update.
                int parent = _tree.ParentOf(folder);
                if (_queued.Add(parent)) _queue.Enqueue(parent);
            }
            else if (_tree.IsPending(folder))
            {
                _tree.SetChildren(folder, []);      // removed while walking: it has no content any more
            }
            return true;
        }
        if (error is UnauthorizedAccessException or System.Security.SecurityException && !root)
        {
            // Not ours to see: keep the folder, drop what was known inside.
            Denied++;
            Removed += _tree.SetChildren(folder, []).Removed;
            _failed.Remove(folder);
            _carried.Remove(folder);
            return true;
        }
        Count(error.GetType().Name);
        if (root || rootGone)
        {
            // The root itself failed, or it went away in the meantime: the whole walk is void.
            ErrorKind = error.GetType().Name;
            Finish(WalkEnd.RootUnavailable);
            return false;
        }
        _failed.Add(folder);
        GiveUpOn(folder);
        return true;
    }

    /// <summary>A folder that cannot be read keeps what is known about it, from this tree or from the older index.</summary>
    void GiveUpOn(int folder)
    {
        if (_tree.IsDead(folder)) return;
        if (_tree.IsPending(folder) && _tree.ChildCount(folder) == 0 && _carryFrom is not null && _tree.CarryOver(folder, _carryFrom))
            _carried.Add(folder);
        if (_tree.IsPending(folder) && _tree.ChildCount(folder) == 0 && !_tree.IsCarried(folder)) _tree.Skip(folder);
        else _tree.LeaveAsItIs(folder);
    }

    void Count(string kind) => _errorKinds[kind] = _errorKinds.GetValueOrDefault(kind) + 1;

    bool RootExists()
    {
        try
        {
            return _lister.DirectoryExists(_rootPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
