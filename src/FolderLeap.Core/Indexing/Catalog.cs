namespace FolderLeap.Core;

public enum RootState
{
    /// <summary>No complete index yet, and no attempt has ended badly.</summary>
    NotScannedYet,
    UpToDate,
    /// <summary>The last scan could not read the root. What was known before is still in use.</summary>
    Unavailable,
    /// <summary>The last scan found far fewer entries; the previous index stays until another scan agrees.</summary>
    DropNotConfirmed,
    /// <summary>The last scan found nothing where there were entries; the previous index stays.</summary>
    EmptyNotAccepted,
    /// <summary>Too many calls to the archive did not return: nothing is read until one does.</summary>
    NotAnswering,
    /// <summary>The last scan ended with an unexpected error.</summary>
    Failed,
}

/// <summary>What the user interface needs to know about one root.</summary>
/// <param name="IndexTimeUtc">When the index in use was last confirmed by a complete scan; null without a complete index.</param>
/// <param name="FailedDirectories">Folders the last complete scan could not read, the ones that did not answer included.</param>
public sealed record RootStatus(
    string Id,
    string Label,
    RootState State,
    int EntryCount,
    DateTime? IndexTimeUtc,
    TimeSpan? LastScanDuration,
    int FailedDirectories,
    bool IsScanning)
{
    /// <summary>Position in the configuration, from 1: the neutral name used in the log and in diagnostics.</summary>
    public int Number { get; init; } = 1;
    public RootKind Kind { get; init; }
    public UpdateMode Mode { get; init; }
    /// <summary>False while the first indexing is not finished: the entries are only a part.</summary>
    public bool HasCompleteIndex { get; init; }
    /// <summary>Time spent so far by the scan in progress; for a first indexing, over all the sessions.</summary>
    public TimeSpan ScanElapsed { get; init; }
    /// <summary>Entries found so far by the scan in progress.</summary>
    public int ScanEntries { get; init; }
    public int ScanFolders { get; init; }
    /// <summary>When the scan in progress last finished reading a folder.</summary>
    public DateTime? LastProgressUtc { get; init; }
    public int TimedOutDirectories { get; init; }
    public int DeniedDirectories { get; init; }
    public int TooDeepDirectories { get; init; }
    public bool LimitReached { get; init; }
    /// <summary>Calls to the archive that have not returned.</summary>
    public int BlockedReaders { get; init; }
    /// <summary>Error types of the last scan with their counts, for example "IOException x2". Never names.</summary>
    public string ErrorKinds { get; init; } = "";
    /// <summary>An update of single folders would have removed too much: it waits for a complete scan.</summary>
    public bool UpdateHeldBack { get; init; }
    public int FolderUpdates { get; init; }
    public DateTime? LastFolderUpdateUtc { get; init; }
    /// <summary>When the next complete scan is due; null when none is planned.</summary>
    public DateTime? NextCheckUtc { get; init; }
    /// <summary>"on", "off" or the type of the error that prevents change notifications.</summary>
    public string Notifications { get; init; } = "";
    public int NotificationsReceived { get; init; }
    public int FoldersWaiting { get; init; }
}

public enum ScanOutcome
{
    Updated,
    Unchanged,
    RootUnavailable,
    KeptPreviousDropNotConfirmed,
    KeptPreviousEmpty,
    /// <summary>The archive stopped answering. What was found so far is kept; the scan continues later.</summary>
    NotAnswering,
    /// <summary>An unexpected error. Nothing was replaced.</summary>
    Failed,
}

public enum UpdateOutcome
{
    /// <summary>The folders were read and nothing differs from the index.</summary>
    Unchanged,
    Updated,
    /// <summary>No complete index yet: single folders are updated only after the first indexing.</summary>
    NotReady,
    /// <summary>The change would remove too much for an update of single folders: left to a complete scan.</summary>
    HeldBack,
    RootUnavailable,
    NotAnswering,
    /// <summary>A complete scan replaced the index in the meantime: ask again.</summary>
    Superseded,
    Failed,
}

/// <summary>Time limits of the catalog. The defaults are the ones the program uses.</summary>
public sealed class CatalogOptions
{
    public WalkOptions Walk { get; set; } = new();

    /// <summary>During a first indexing, what was found becomes searchable at most this often.</summary>
    public TimeSpan PartialPublishGap { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>During a first indexing, the work done is saved at most this often.</summary>
    public TimeSpan CheckpointGap { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// After making the found entries searchable or saving them, the same is not done again before this
    /// many times the time it took: on a very large archive these steps stay around 5% of the time.
    /// </summary>
    public int BudgetFactor { get; set; } = 20;

    /// <summary>An index changed by updates of single folders is written to disk this long after the first change.</summary>
    public TimeSpan SaveDelay { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>
/// The searchable index of all roots plus what is needed to turn a result into a real path.
/// Immutable: every update publishes a new view.
/// </summary>
public sealed class CatalogView
{
    readonly RootConfig[] _roots;
    readonly int[] _rootEntryIds;       // ascending: entries of root r are _rootEntryIds[r] .. _rootEntryIds[r + 1] - 1

    internal CatalogView(NameIndex index, RootConfig[] roots, int[] rootEntryIds)
    {
        Index = index;
        _roots = roots;
        _rootEntryIds = rootEntryIds;
    }

    public static CatalogView Empty { get; } = new(NameIndex.Empty, [], []);

    public NameIndex Index { get; }

    public int RootCount => _roots.Length;

    /// <summary>The configured root an entry belongs to.</summary>
    public RootConfig RootOf(int id)
    {
        if ((uint)id >= (uint)Index.Count) throw new ArgumentOutOfRangeException(nameof(id));
        int position = Array.BinarySearch(_rootEntryIds, id);
        if (position < 0) position = ~position - 1;
        return _roots[position];
    }

    public bool IsRoot(int id) => Index.GetParent(id) < 0;

    /// <summary>Real path of an entry on this computer.</summary>
    public string FullPathOf(int id)
    {
        var root = RootOf(id);
        return IsRoot(id) ? root.Path : Path.Join(root.Path, Index.RelativePathOf(id, Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Names from the root label down to the entry. Without <paramref name="includeRootLabel"/> the label
    /// is left out, unless the entry is the root itself.
    /// </summary>
    public List<string> DisplayPartsOf(int id, bool includeRootLabel)
    {
        var parts = new List<string>();
        for (int e = id; e >= 0; e = Index.GetParent(e))
            if (includeRootLabel || Index.GetParent(e) >= 0 || e == id) parts.Add(Index.GetName(e));
        parts.Reverse();
        return parts;
    }

    /// <summary>Path for display: labels and names joined by <paramref name="separator"/>.</summary>
    public string DisplayPathOf(int id, string separator, bool includeRootLabel) =>
        string.Join(separator, DisplayPartsOf(id, includeRootLabel));
}

/// <summary>
/// Keeps one snapshot per configured root and the merged index built from them. Each root is scanned,
/// judged and saved on its own, so a root that is offline never affects the others. Thread-safe.
///
/// Three things change the index of a root:
/// a complete scan, judged as a whole by rule 3 before it replaces anything;
/// the first indexing, whose findings are searchable while it goes on and are kept apart from complete
/// indexes (in memory by a flag, on disk in another file) so that they are never taken for one;
/// and updates of single folders, which only start from a complete index and can never remove more
/// than one complete scan would be allowed to.
/// </summary>
public sealed class Catalog
{
    /// <summary>Folders remembered for reading again after a complete scan; beyond this they are not tracked one by one.</summary>
    const int MaxTouched = 5000;

    sealed class Root(RootConfig config, int number)
    {
        public readonly RootConfig Config = config;
        public readonly int Number = number;
        public readonly SnapshotGuard Guard = new();
        public readonly Lock ScanGate = new();
        public readonly Lock UpdateGate = new();
        public readonly BlockedReaders Blocked = new();
        public RootSnapshot? Snapshot;
        public bool IsPartial;                  // Snapshot comes from a first indexing that is not finished
        public FolderTree? ResumeTree;          // the unfinished first indexing, to continue from
        public TimeSpan ElapsedBefore;          // time spent on it by earlier attempts
        public RootState State = RootState.NotScannedYet;
        public DateTime? IndexTimeUtc;
        public TimeSpan? LastScanDuration;
        public int Failed, TimedOut, Denied, TooDeep;
        public bool LimitReached;
        public string ErrorKinds = "";
        public bool IsScanning;
        public TimeSpan ScanElapsed;
        public int ScanEntries, ScanFolders;
        public DateTime? LastProgressUtc;
        public int Baseline;                    // entries when the last complete scan was accepted
        public int RemovedSinceBaseline;        // entries removed since then by updates of single folders
        public bool HeldBack;
        public bool Unsaved;
        public long UnsavedSince;
        public List<string>? Touched;           // folders updated while a complete scan was running
        public int FolderUpdates;
        public DateTime? LastFolderUpdateUtc;

        public string Name => "archive " + Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    readonly Root[] _roots;
    readonly string _dataDirectory;
    readonly NameFilter _filter;
    readonly IDirectoryLister _lister;
    readonly TimeProvider _time;
    readonly Action<string> _log;
    readonly CatalogOptions _options;
    readonly Lock _gate = new();
    readonly Lock _rebuildGate = new();
    readonly Lock _stateGate = new();
    CatalogView _view = CatalogView.Empty;
    long _version, _builtVersion = -1;
    double _lastRebuildMs;

    /// <param name="roots">Roots in configuration order: with equal scores, earlier roots come first in results.</param>
    /// <param name="dataDirectory">Folder for the index files. Created when missing.</param>
    /// <param name="log">Receives short messages without file, folder or archive names.</param>
    public Catalog(IEnumerable<RootConfig> roots, string dataDirectory, NameFilter filter,
        IDirectoryLister? lister = null, TimeProvider? timeProvider = null, Action<string>? log = null, CatalogOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        ArgumentNullException.ThrowIfNull(filter);
        _roots = roots.Select((r, i) => new Root(r, i + 1)).ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in _roots)
        {
            if (!AppConfig.IsValidId(root.Config.Id)) throw new ArgumentException($"Invalid root id '{root.Config.Id}'.", nameof(roots));
            if (!ids.Add(root.Config.Id)) throw new ArgumentException($"Duplicate root id '{root.Config.Id}'.", nameof(roots));
            if (string.IsNullOrEmpty(root.Config.Label)) throw new ArgumentException($"Root '{root.Config.Id}' has no label.", nameof(roots));
            if (string.IsNullOrEmpty(root.Config.Path)) throw new ArgumentException($"Root '{root.Config.Id}' has no path.", nameof(roots));
        }
        _dataDirectory = dataDirectory;
        _filter = filter;
        _lister = lister ?? FileSystemLister.Instance;
        _time = timeProvider ?? TimeProvider.System;
        _log = log ?? (_ => { });
        _options = options ?? new CatalogOptions();
        Scanner = new DirectoryScanner(_lister, filter, _time, _options.Walk);
        Publish();
    }

    /// <summary>Raised, on the thread that made the change, after a new view or a new status is available.</summary>
    public event Action? Changed;

    public DirectoryScanner Scanner { get; }

    /// <summary>The index to search right now. Keep the reference for the whole operation: ids belong to one view.</summary>
    public CatalogView Current => Volatile.Read(ref _view);

    public IReadOnlyList<string> RootIds => _roots.Select(r => r.Config.Id).ToArray();

    /// <summary>Folder where the index files are written.</summary>
    public string DataDirectory => _dataDirectory;

    /// <summary>How long the last rebuild of the merged index took.</summary>
    public TimeSpan LastRebuildTime => TimeSpan.FromMilliseconds(Volatile.Read(ref _lastRebuildMs));

    public string IndexFilePath(string rootId) => Path.Combine(_dataDirectory, $"index-{rootId}.bin");

    /// <summary>File of a first indexing that is not finished. Never read as an index.</summary>
    public string PartialFilePath(string rootId) => Path.Combine(_dataDirectory, $"partial-{rootId}.bin");

    string StateFilePath => Path.Combine(_dataDirectory, "scan-state.json");

    public List<RootStatus> GetStatuses()
    {
        lock (_gate) return _roots.Select(StatusOf).ToList();
    }

    public RootStatus GetStatus(string rootId)
    {
        var root = Find(rootId);
        lock (_gate) return StatusOf(root);
    }

    RootStatus StatusOf(Root r) =>
        new(r.Config.Id, r.Config.Label, r.State, r.Snapshot?.Count ?? 0, r.IndexTimeUtc, r.LastScanDuration,
            r.Failed + r.TimedOut, r.IsScanning)
        {
            Number = r.Number,
            Kind = r.Config.Kind,
            Mode = r.Config.Mode,
            HasCompleteIndex = r.Snapshot is not null && !r.IsPartial,
            ScanElapsed = r.IsScanning || r.Snapshot is null || r.IsPartial ? r.ScanElapsed : TimeSpan.Zero,
            ScanEntries = r.ScanEntries,
            ScanFolders = r.ScanFolders,
            LastProgressUtc = r.LastProgressUtc,
            TimedOutDirectories = r.TimedOut,
            DeniedDirectories = r.Denied,
            TooDeepDirectories = r.TooDeep,
            LimitReached = r.LimitReached,
            BlockedReaders = r.Blocked.Count,
            ErrorKinds = r.ErrorKinds,
            UpdateHeldBack = r.HeldBack,
            FolderUpdates = r.FolderUpdates,
            LastFolderUpdateUtc = r.LastFolderUpdateUtc,
        };

    Root Find(string rootId) =>
        _roots.FirstOrDefault(r => r.Config.Id == rootId) ?? throw new ArgumentException($"Unknown root '{rootId}'.", nameof(rootId));

    DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Loads what was saved for every root, so searching works before any scan: the index of the last
    /// complete scan, or else the findings of a first indexing that was interrupted.
    /// </summary>
    public void LoadSaved()
    {
        bool any = false;
        var state = ScanStateFile.Load(StateFilePath);
        foreach (var root in _roots)
        {
            string id = root.Config.Id;
            var snapshot = SnapshotFile.TryLoad(IndexFilePath(id), root.Config.Path);
            if (snapshot is not null)
            {
                lock (_gate)
                {
                    if (root.Snapshot is not null) continue;        // a scan was faster
                    root.Snapshot = snapshot;
                    root.IsPartial = false;
                    root.IndexTimeUtc = snapshot.ScannedAtUtc;
                    if (state.Roots.TryGetValue(id, out var saved)
                        && string.Equals(saved.Path, root.Config.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        if (saved.LastFullUtc > snapshot.ScannedAtUtc && saved.LastFullUtc <= UtcNow) root.IndexTimeUtc = saved.LastFullUtc;
                        if (saved.Seconds is >= 0 and < 1e7) root.LastScanDuration = TimeSpan.FromSeconds(saved.Seconds);
                    }
                    root.State = RootState.UpToDate;
                    root.Baseline = snapshot.Count;
                    _version++;
                    any = true;
                }
                _log($"{root.Name}: loaded saved index, {snapshot.Count} entries");
                continue;
            }
            var partial = PartialFile.TryLoad(PartialFilePath(id), root.Config.Path, _filter.Signature, UtcNow);
            if (partial is null) continue;
            var tree = FolderTree.FromSnapshot(partial.Snapshot, partial.Unread);
            lock (_gate)
            {
                if (root.Snapshot is not null) continue;
                root.Snapshot = partial.Snapshot;
                root.IsPartial = true;
                root.ResumeTree = tree;
                root.ElapsedBefore = root.ScanElapsed = partial.Elapsed;
                root.ScanEntries = partial.Snapshot.Count;
                _version++;
                any = true;
            }
            _log($"{root.Name}: loaded unfinished first indexing, {partial.Snapshot.Count} entries");
        }
        if (!any) return;
        Publish();
        Changed?.Invoke();
    }

    /// <summary>
    /// Scans one root completely, or goes on with its first indexing, and applies the result if it passes
    /// the guard. Other roots are not touched. Two scans of the same root never run together: the second
    /// waits for the first.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// The token was cancelled. An index in use does not change; a first indexing keeps what it found.
    /// </exception>
    public ScanOutcome Scan(string rootId, CancellationToken ct = default)
    {
        var root = Find(rootId);
        lock (root.ScanGate)
        {
            RootSnapshot? previous;
            FolderTree tree;
            TimeSpan elapsedBefore;
            lock (_gate)
            {
                previous = root.IsPartial ? null : root.Snapshot;
                tree = previous is null ? root.ResumeTree ?? new FolderTree() : new FolderTree();
                elapsedBefore = previous is null ? root.ElapsedBefore : TimeSpan.Zero;
                root.ResumeTree = null;
                root.IsScanning = true;
                root.ScanElapsed = elapsedBefore;
                root.ScanEntries = tree.Count;
                root.ScanFolders = 0;
                root.LastProgressUtc = UtcNow;
                root.Touched = null;
            }
            bool first = previous is null;
            _log(!first ? $"{root.Name}: check started, {previous!.Count} entries in the index"
                : tree.Count > 0 ? $"{root.Name}: first indexing resumed, {tree.Count} entries found before"
                : $"{root.Name}: first indexing started");
            Changed?.Invoke();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ScanOutcome outcome;
            try
            {
                var walk = new TreeWalk(_lister, _filter, root.Config.Path, tree, previous, _options.Walk, root.Blocked);
                foreach (int folder in tree.PendingByLevel()) walk.Enqueue(folder);
                var progress = new ScanProgress(this, root, walk, watch, elapsedBefore, first);
                var end = walk.Run(ct, progress.Tick);
                progress.Tick();
                if (end == WalkEnd.Completed)
                {
                    outcome = Apply(root, tree, walk, elapsedBefore + watch.Elapsed, first);
                }
                else
                {
                    if (first) progress.Keep(end != WalkEnd.Failed);
                    lock (_gate)
                    {
                        if (first) root.ElapsedBefore = elapsedBefore + watch.Elapsed;
                        else root.LastScanDuration = watch.Elapsed;
                        root.State = end switch
                        {
                            WalkEnd.RootUnavailable => RootState.Unavailable,
                            WalkEnd.NotAnswering => RootState.NotAnswering,
                            WalkEnd.Failed => RootState.Failed,
                            _ => root.State,
                        };
                        if (end != WalkEnd.Cancelled) root.ErrorKinds = Describe(walk.ErrorKinds, walk.ErrorKind);
                    }
                    if (end == WalkEnd.Cancelled)
                    {
                        _log($"{root.Name}: scan interrupted, {tree.Count} entries, {watch.Elapsed.TotalMilliseconds:F0} ms");
                        throw new OperationCanceledException(ct);
                    }
                    outcome = end switch
                    {
                        WalkEnd.RootUnavailable => ScanOutcome.RootUnavailable,
                        WalkEnd.NotAnswering => ScanOutcome.NotAnswering,
                        _ => ScanOutcome.Failed,
                    };
                }
                _log($"{root.Name}: scan {outcome}, {tree.Count} entries, {watch.Elapsed.TotalMilliseconds:F0} ms, " +
                     $"folders {walk.FoldersRead}, failed {walk.Failed}, carried over {walk.CarriedOver}, denied {walk.Denied}, " +
                     $"timed out {walk.TimedOut}, too deep {walk.TooDeep}" + (walk.LimitReached ? ", entry limit reached" : "") +
                     (walk.ErrorKind is null ? "" : $", error {walk.ErrorKind}"));
            }
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
            {
                // A scan must never take the program down. No message: it could contain a path.
                lock (_gate)
                {
                    root.State = RootState.Failed;
                    root.ErrorKinds = e.GetType().Name;
                }
                _log($"{root.Name}: scan Failed, {e.GetType().Name}");
                outcome = ScanOutcome.Failed;
            }
            finally
            {
                lock (_gate) root.IsScanning = false;
            }
            Changed?.Invoke();
            return outcome;
        }
    }

    /// <summary>What happens while a scan runs: figures for the status line, partial results, saved progress, sparse log lines.</summary>
    sealed class ScanProgress(Catalog catalog, Root root, TreeWalk walk, System.Diagnostics.Stopwatch watch, TimeSpan elapsedBefore, bool first)
    {
        int _seenFolders = -1, _publishedFolders, _savedFolders;
        long _nextPublish, _nextSave = Environment.TickCount64 + (long)catalog._options.CheckpointGap.TotalMilliseconds;
        TimeSpan _nextLog = TimeSpan.FromMinutes(1);

        public void Tick()
        {
            int entries, folders;
            lock (walk.Gate)
            {
                entries = walk.Tree.Count;
                folders = walk.FoldersRead;
            }
            var elapsed = elapsedBefore + watch.Elapsed;
            lock (catalog._gate)
            {
                root.ScanElapsed = elapsed;
                root.ScanEntries = entries;
                root.ScanFolders = folders;
                if (folders != _seenFolders) root.LastProgressUtc = catalog.UtcNow;
                _seenFolders = folders;
            }
            if (first && folders > 0)
            {
                long now = Environment.TickCount64;
                if (folders != _publishedFolders && now >= _nextPublish) Publish();
                if (folders != _savedFolders && now >= _nextSave) Save();
            }
            if (watch.Elapsed >= _nextLog)
            {
                catalog._log($"{root.Name}: {(first ? "first indexing" : "check")} in progress, {entries} entries, {folders} folders, " +
                             $"{elapsed.TotalMinutes:F0} min, timed out {walk.TimedOut}, waiting calls {root.Blocked.Count}");
                _nextLog = _nextLog < TimeSpan.FromMinutes(30) ? _nextLog * 2 : _nextLog + TimeSpan.FromMinutes(30);
            }
        }

        /// <summary>A first indexing stopped before the end: what it found stays searchable and is continued later.</summary>
        public void Keep(bool resumable)
        {
            if (walk.FoldersRead > 0 || walk.Tree.Count > 0)
            {
                if (walk.FoldersRead != _publishedFolders) Publish();
                if (resumable) Save();
            }
            if (resumable)
            {
                lock (catalog._gate) root.ResumeTree = walk.Tree;
            }
            else
            {
                TryDelete(catalog.PartialFilePath(root.Config.Id));     // do not start from the same point again
            }
        }

        void Publish()
        {
            long started = Environment.TickCount64;
            RootSnapshot snapshot;
            int folders;
            lock (walk.Gate)
            {
                folders = walk.FoldersRead;
                snapshot = walk.Tree.ToSnapshot(root.Config.Path, catalog.UtcNow, out _);
            }
            lock (catalog._gate)
            {
                root.Snapshot = snapshot;
                root.IsPartial = true;
                catalog._version++;
            }
            catalog.Publish();
            _publishedFolders = folders;
            long cost = Environment.TickCount64 - started;
            _nextPublish = Environment.TickCount64 + Math.Max((long)catalog._options.PartialPublishGap.TotalMilliseconds, cost * catalog._options.BudgetFactor);
            catalog.Changed?.Invoke();
        }

        void Save()
        {
            long started = Environment.TickCount64;
            RootSnapshot snapshot;
            byte[]? unread;
            int folders;
            lock (walk.Gate)
            {
                folders = walk.FoldersRead;
                snapshot = walk.Tree.ToSnapshot(root.Config.Path, catalog.UtcNow, out unread);
            }
            try
            {
                Directory.CreateDirectory(catalog._dataDirectory);
                PartialFile.Save(catalog.PartialFilePath(root.Config.Id),
                    new PartialScan(snapshot, unread ?? new byte[snapshot.Count], elapsedBefore + watch.Elapsed, catalog._filter.Signature));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                catalog._log($"{root.Name}: progress not saved, {e.GetType().Name}");
            }
            _savedFolders = folders;
            long cost = Environment.TickCount64 - started;
            _nextSave = Environment.TickCount64 + Math.Max((long)catalog._options.CheckpointGap.TotalMilliseconds, cost * catalog._options.BudgetFactor);
        }
    }

    ScanOutcome Apply(Root root, FolderTree tree, TreeWalk walk, TimeSpan duration, bool first)
    {
        var snapshot = tree.ToSnapshot(root.Config.Path, UtcNow, out _);
        RootSnapshot? toSave = null;
        ScanOutcome outcome;
        lock (_gate)
        {
            // What is compared and replaced is the complete index in use now: it may have been updated
            // folder by folder while this scan ran. An unfinished first indexing is never a term of comparison.
            var live = root.IsPartial ? null : root.Snapshot;
            root.LastScanDuration = duration;
            switch (root.Guard.Evaluate(live?.Count, snapshot.Count))
            {
                case GuardDecision.KeepPreviousDropNotConfirmed:
                    root.State = RootState.DropNotConfirmed;
                    return ScanOutcome.KeptPreviousDropNotConfirmed;
                case GuardDecision.KeepPreviousEmpty:
                    root.State = RootState.EmptyNotAccepted;
                    return ScanOutcome.KeptPreviousEmpty;
            }
            root.State = RootState.UpToDate;
            root.IndexTimeUtc = snapshot.ScannedAtUtc;
            root.Failed = walk.Failed;
            root.TimedOut = walk.TimedOut;
            root.Denied = walk.Denied;
            root.TooDeep = walk.TooDeep;
            root.LimitReached = walk.LimitReached;
            root.ErrorKinds = Describe(walk.ErrorKinds, null);
            root.Baseline = snapshot.Count;
            root.RemovedSinceBaseline = 0;
            root.HeldBack = false;
            root.ElapsedBefore = TimeSpan.Zero;
            if (live is not null && live.ContentEquals(snapshot))
            {
                outcome = ScanOutcome.Unchanged;        // same entries: keep the index and the ids as they are
            }
            else
            {
                root.Snapshot = snapshot;
                root.IsPartial = false;
                root.Unsaved = false;
                _version++;
                toSave = snapshot;
                outcome = ScanOutcome.Updated;
            }
        }
        if (toSave is not null)
        {
            Publish();
            Save(root, toSave);
        }
        if (first) TryDelete(PartialFilePath(root.Config.Id));
        SaveState(root, snapshot.ScannedAtUtc, duration);
        return outcome;
    }

    /// <summary>
    /// Reads again the given folders of a root and applies what changed. Only the listed folders are read,
    /// plus the folders that turn out to be new; with <paramref name="alsoSubfolders"/>, also up to that
    /// many known folders inside them. A path that is not a known folder stands for the closest known
    /// folder above it.
    ///
    /// Rule 3 holds here as for a complete scan. Nothing is applied when the root cannot be read or shows
    /// no entries at all, and since the last complete scan these updates may remove, all together, no more
    /// than what one complete scan is allowed to lose: beyond that the change waits for a complete scan.
    /// </summary>
    public UpdateOutcome UpdateFolders(string rootId, IReadOnlyCollection<string> fullPaths, CancellationToken ct = default, int alsoSubfolders = 0)
    {
        var root = Find(rootId);
        ArgumentNullException.ThrowIfNull(fullPaths);
        lock (root.UpdateGate)
        {
            RootSnapshot? before;
            lock (_gate) before = root.IsPartial ? null : root.Snapshot;
            if (before is null) return UpdateOutcome.NotReady;
            try
            {
                var tree = FolderTree.FromSnapshot(before);
                var walk = new TreeWalk(_lister, _filter, root.Config.Path, tree, null, _options.Walk, root.Blocked, update: true)
                {
                    ExtraFolders = alsoSubfolders,
                };
                int asked = 0;
                foreach (var path in fullPaths)
                {
                    if (!PathScope.Contains(root.Config.Path, path)) continue;
                    string relative = path[Math.Min(path.Length, Path.TrimEndingDirectorySeparator(root.Config.Path).Length)..];
                    var names = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
                    walk.Enqueue(tree.FindClosestFolder(names));
                    asked++;
                }
                if (asked == 0) return UpdateOutcome.Unchanged;

                var end = walk.Run(ct);
                if (end == WalkEnd.Cancelled) throw new OperationCanceledException(ct);
                if (end != WalkEnd.Completed)
                {
                    _log($"{root.Name}: folder update {end}" + (walk.ErrorKind is null ? "" : $", error {walk.ErrorKind}"));
                    return end switch
                    {
                        WalkEnd.RootUnavailable => UpdateOutcome.RootUnavailable,
                        WalkEnd.NotAnswering => UpdateOutcome.NotAnswering,
                        _ => UpdateOutcome.Failed,
                    };
                }

                UpdateOutcome outcome;
                lock (_gate)
                {
                    root.FolderUpdates++;
                    root.LastFolderUpdateUtc = UtcNow;
                    if (!ReferenceEquals(root.Snapshot, before) || root.IsPartial) return UpdateOutcome.Superseded;
                    if (root.IsScanning && asked > 0)
                    {
                        // The scan in progress may have read these folders before they changed: read them again after it.
                        root.Touched ??= [];
                        foreach (var path in fullPaths)
                            if (root.Touched.Count < MaxTouched) root.Touched.Add(path);
                    }
                    long allowed = (long)Math.Max(root.Baseline, before.Count) * SnapshotGuard.MaxDropPercent;
                    if (walk.RootFoundEmpty || ((long)root.RemovedSinceBaseline + walk.Removed) * 100 > allowed && walk.Removed > 0)
                    {
                        root.HeldBack = true;
                        outcome = UpdateOutcome.HeldBack;
                    }
                    else if (walk.Added == 0 && walk.Removed == 0)
                    {
                        return UpdateOutcome.Unchanged;
                    }
                    else
                    {
                        root.Snapshot = tree.ToSnapshot(root.Config.Path, before.ScannedAtUtc, out _);
                        root.RemovedSinceBaseline += walk.Removed;
                        if (!root.Unsaved) root.UnsavedSince = Environment.TickCount64;
                        root.Unsaved = true;
                        _version++;
                        outcome = UpdateOutcome.Updated;
                    }
                }
                if (outcome == UpdateOutcome.Updated) Publish();
                _log($"{root.Name}: folder update {outcome}, folders {walk.FoldersRead}, added {walk.Added}, removed {walk.Removed}, failed {walk.Failed + walk.TimedOut}");
                Changed?.Invoke();
                return outcome;
            }
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
            {
                _log($"{root.Name}: folder update Failed, {e.GetType().Name}");
                return UpdateOutcome.Failed;
            }
        }
    }

    /// <summary>
    /// Folders that were updated while the last complete scan was running, to be read once more now that
    /// it is over. The list is emptied.
    /// </summary>
    public List<string> TakeTouchedFolders(string rootId)
    {
        var root = Find(rootId);
        lock (_gate)
        {
            var touched = root.Touched ?? [];
            root.Touched = null;
            return touched;
        }
    }

    /// <summary>
    /// Writes the index of a root when updates of single folders changed it and it has not been saved for
    /// a while, or at once with <paramref name="force"/>. Small updates do not write the file each time.
    /// </summary>
    /// <returns>True when there are still changes waiting to be saved.</returns>
    public bool SaveIfDue(string rootId, bool force = false)
    {
        var root = Find(rootId);
        RootSnapshot? snapshot;
        lock (_gate)
        {
            if (!root.Unsaved || root.IsPartial || root.Snapshot is null) return false;
            if (!force && Environment.TickCount64 - root.UnsavedSince < (long)_options.SaveDelay.TotalMilliseconds) return true;
            snapshot = root.Snapshot;
            root.Unsaved = false;
        }
        Save(root, snapshot);
        return false;
    }

    /// <summary>Writes every index that has changes not saved yet. Call before the program ends.</summary>
    public void Flush()
    {
        foreach (var root in _roots) SaveIfDue(root.Config.Id, force: true);
    }

    void Save(Root root, RootSnapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            SnapshotFile.Save(IndexFilePath(root.Config.Id), snapshot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log($"{root.Name}: index not saved, {e.GetType().Name}");
        }
    }

    void SaveState(Root root, DateTime lastFullUtc, TimeSpan duration)
    {
        try
        {
            lock (_stateGate)
            {
                Directory.CreateDirectory(_dataDirectory);
                var state = ScanStateFile.Load(StateFilePath);
                state.Roots[root.Config.Id] = new ScanStateFile.Entry { Path = root.Config.Path, LastFullUtc = lastFullUtc, Seconds = duration.TotalSeconds };
                foreach (var id in state.Roots.Keys.Where(id => _roots.All(r => r.Config.Id != id)).ToList()) state.Roots.Remove(id);
                state.Save(StateFilePath);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log($"{root.Name}: scan state not saved, {e.GetType().Name}");
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover file is ignored as soon as a complete index exists.
        }
    }

    static string Describe(IReadOnlyDictionary<string, int> kinds, string? fatal)
    {
        var parts = kinds.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} x{k.Value}").ToList();
        if (fatal is not null && !kinds.ContainsKey(fatal)) parts.Add(fatal);
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Builds the merged index from the current snapshots and puts it in use. The work is done outside the
    /// lock that protects the state, so asking for the status never waits for it.
    /// </summary>
    void Publish()
    {
        lock (_rebuildGate)
        {
            long version;
            var snapshots = new RootSnapshot?[_roots.Length];
            lock (_gate)
            {
                version = _version;
                for (int r = 0; r < _roots.Length; r++) snapshots[r] = _roots[r].Snapshot;
            }
            if (version == _builtVersion) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int total = _roots.Length;
            foreach (var snapshot in snapshots) total += snapshot?.Count ?? 0;
            var builder = new NameIndexBuilder(total);
            var rootEntryIds = new int[_roots.Length];
            for (int r = 0; r < _roots.Length; r++)
            {
                int rootEntry = builder.Add(_roots[r].Config.Label, -1, true);
                rootEntryIds[r] = rootEntry;
                if (snapshots[r] is not { } snapshot) continue;
                int offset = rootEntry + 1;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    int parent = snapshot.GetParent(i);
                    builder.Add(snapshot.GetName(i), parent < 0 ? rootEntry : offset + parent, snapshot.IsDirectory(i));
                }
            }
            var view = new CatalogView(builder.Build(), _roots.Select(r => r.Config).ToArray(), rootEntryIds);
            Volatile.Write(ref _view, view);
            _builtVersion = version;
            Volatile.Write(ref _lastRebuildMs, watch.Elapsed.TotalMilliseconds);
        }
    }
}
