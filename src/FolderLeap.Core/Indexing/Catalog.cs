namespace FolderLeap.Core;

public enum RootState
{
    /// <summary>No index yet: never scanned and nothing saved.</summary>
    NotScannedYet,
    UpToDate,
    /// <summary>The last scan could not read the root. The previous index, if any, is still in use.</summary>
    Unavailable,
    /// <summary>The last scan found far fewer entries; the previous index stays until another scan agrees.</summary>
    DropNotConfirmed,
    /// <summary>The last scan found nothing where there were entries; the previous index stays.</summary>
    EmptyNotAccepted,
}

/// <summary>What the user interface needs to know about one root.</summary>
/// <param name="IndexTimeUtc">When the index in use was last confirmed by a scan; null without an index.</param>
public sealed record RootStatus(
    string Id,
    string Label,
    RootState State,
    int EntryCount,
    DateTime? IndexTimeUtc,
    TimeSpan? LastScanDuration,
    int FailedDirectories,
    bool IsScanning);

public enum ScanOutcome
{
    Updated,
    Unchanged,
    RootUnavailable,
    KeptPreviousDropNotConfirmed,
    KeptPreviousEmpty,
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
/// </summary>
public sealed class Catalog
{
    sealed class Root(RootConfig config)
    {
        public readonly RootConfig Config = config;
        public readonly SnapshotGuard Guard = new();
        public readonly Lock ScanGate = new();
        public RootSnapshot? Snapshot;
        public RootState State = RootState.NotScannedYet;
        public DateTime? IndexTimeUtc;
        public TimeSpan? LastScanDuration;
        public int FailedDirectories;
        public bool IsScanning;
    }

    readonly Root[] _roots;
    readonly string _dataDirectory;
    readonly TimeProvider _time;
    readonly Action<string> _log;
    readonly Lock _gate = new();
    CatalogView _view = CatalogView.Empty;

    /// <param name="roots">Roots in configuration order: with equal scores, earlier roots come first in results.</param>
    /// <param name="dataDirectory">Folder for the index files. Created when missing.</param>
    /// <param name="log">Receives short messages without file or folder names.</param>
    public Catalog(IEnumerable<RootConfig> roots, string dataDirectory, NameFilter filter,
        IDirectoryLister? lister = null, TimeProvider? timeProvider = null, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        ArgumentNullException.ThrowIfNull(filter);
        _roots = roots.Select(r => new Root(r)).ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in _roots)
        {
            if (!AppConfig.IsValidId(root.Config.Id)) throw new ArgumentException($"Invalid root id '{root.Config.Id}'.", nameof(roots));
            if (!ids.Add(root.Config.Id)) throw new ArgumentException($"Duplicate root id '{root.Config.Id}'.", nameof(roots));
            if (string.IsNullOrEmpty(root.Config.Label)) throw new ArgumentException($"Root '{root.Config.Id}' has no label.", nameof(roots));
            if (string.IsNullOrEmpty(root.Config.Path)) throw new ArgumentException($"Root '{root.Config.Id}' has no path.", nameof(roots));
        }
        _dataDirectory = dataDirectory;
        _time = timeProvider ?? TimeProvider.System;
        _log = log ?? (_ => { });
        Scanner = new DirectoryScanner(lister ?? FileSystemLister.Instance, filter, _time);
        Rebuild();
    }

    /// <summary>Raised, on the thread that made the change, after a new view or a new status is available.</summary>
    public event Action? Changed;

    public DirectoryScanner Scanner { get; }

    /// <summary>The index to search right now. Keep the reference for the whole operation: ids belong to one view.</summary>
    public CatalogView Current => Volatile.Read(ref _view);

    public IReadOnlyList<string> RootIds => _roots.Select(r => r.Config.Id).ToArray();

    /// <summary>Folder where the index files are written.</summary>
    public string DataDirectory => _dataDirectory;

    public string IndexFilePath(string rootId) => Path.Combine(_dataDirectory, $"index-{rootId}.bin");

    public List<RootStatus> GetStatuses()
    {
        lock (_gate)
        {
            return _roots.Select(r => new RootStatus(r.Config.Id, r.Config.Label, r.State, r.Snapshot?.Count ?? 0,
                r.IndexTimeUtc, r.LastScanDuration, r.FailedDirectories, r.IsScanning)).ToList();
        }
    }

    /// <summary>Loads the saved index of every root, so searching works before the first scan ends.</summary>
    public void LoadSaved()
    {
        bool any = false;
        foreach (var root in _roots)
        {
            var snapshot = SnapshotFile.TryLoad(IndexFilePath(root.Config.Id), root.Config.Path);
            if (snapshot is null) continue;
            lock (_gate)
            {
                if (root.Snapshot is not null) continue;        // a scan was faster
                root.Snapshot = snapshot;
                root.IndexTimeUtc = snapshot.ScannedAtUtc;
                root.State = RootState.UpToDate;
                any = true;
            }
            _log($"root {root.Config.Id}: loaded saved index, {snapshot.Count} entries");
        }
        if (!any) return;
        lock (_gate) Rebuild();
        Changed?.Invoke();
    }

    /// <summary>
    /// Scans one root and applies the result if it passes the guard. Other roots are not touched.
    /// Two scans of the same root never run together: the second waits for the first.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled; nothing changes.</exception>
    public ScanOutcome Scan(string rootId, CancellationToken ct = default)
    {
        var root = _roots.FirstOrDefault(r => r.Config.Id == rootId)
            ?? throw new ArgumentException($"Unknown root '{rootId}'.", nameof(rootId));
        lock (root.ScanGate)
        {
            RootSnapshot? previous;
            lock (_gate)
            {
                previous = root.Snapshot;
                root.IsScanning = true;
            }
            Changed?.Invoke();
            ScanOutcome outcome;
            try
            {
                var result = Scanner.Scan(root.Config.Path, previous, ct);
                outcome = Apply(root, previous, result);
                _log($"root {root.Config.Id}: scan {outcome}, {result.Snapshot?.Count ?? 0} entries, " +
                     $"{result.Duration.TotalMilliseconds:F0} ms, failed {result.FailedDirectories}, " +
                     $"carried over {result.CarriedOverDirectories}, denied {result.DeniedDirectories}" +
                     (result.ErrorKind is null ? "" : $", error {result.ErrorKind}"));
            }
            finally
            {
                lock (_gate) root.IsScanning = false;
            }
            Changed?.Invoke();
            return outcome;
        }
    }

    ScanOutcome Apply(Root root, RootSnapshot? previous, ScanResult result)
    {
        RootSnapshot? toSave = null;
        ScanOutcome outcome;
        lock (_gate)
        {
            root.LastScanDuration = result.Duration;
            if (result.Status == ScanStatus.RootUnavailable || result.Snapshot is null)
            {
                root.State = RootState.Unavailable;
                return ScanOutcome.RootUnavailable;
            }
            var snapshot = result.Snapshot;
            switch (root.Guard.Evaluate(previous?.Count, snapshot.Count))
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
            root.FailedDirectories = result.FailedDirectories;
            if (previous is not null && previous.ContentEquals(snapshot))
            {
                outcome = ScanOutcome.Unchanged;        // same entries: keep the index and the ids as they are
            }
            else
            {
                root.Snapshot = snapshot;
                Rebuild();
                toSave = snapshot;
                outcome = ScanOutcome.Updated;
            }
        }
        if (toSave is not null) Save(root, toSave);
        return outcome;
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
            _log($"root {root.Config.Id}: index not saved, {e.GetType().Name}");
        }
    }

    /// <summary>Builds the merged index from the current snapshots. Call with <see cref="_gate"/> held.</summary>
    void Rebuild()
    {
        int total = _roots.Length;
        foreach (var root in _roots) total += root.Snapshot?.Count ?? 0;
        var builder = new NameIndexBuilder(total);
        var rootEntryIds = new int[_roots.Length];
        for (int r = 0; r < _roots.Length; r++)
        {
            int rootEntry = builder.Add(_roots[r].Config.Label, -1, true);
            rootEntryIds[r] = rootEntry;
            if (_roots[r].Snapshot is not { } snapshot) continue;
            int offset = rootEntry + 1;
            for (int i = 0; i < snapshot.Count; i++)
            {
                int parent = snapshot.GetParent(i);
                builder.Add(snapshot.GetName(i), parent < 0 ? rootEntry : offset + parent, snapshot.IsDirectory(i));
            }
        }
        var view = new CatalogView(builder.Build(), _roots.Select(r => r.Config).ToArray(), rootEntryIds);
        Volatile.Write(ref _view, view);
    }
}
