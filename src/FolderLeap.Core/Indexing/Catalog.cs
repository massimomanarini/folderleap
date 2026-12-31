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
    /// <summary>Entries held in the small part of the index: what changed since the two parts were last put together.</summary>
    public int PendingChanges { get; init; }
    /// <summary>Folders whose content is held in the small part.</summary>
    public int ChangedFolders { get; init; }
    /// <summary>How many times the two parts were put together since the program started.</summary>
    public int Merges { get; init; }
    /// <summary>What kind of drive the archive is on, as found by the last complete scan of this session; null when not known.</summary>
    public VolumeFacts? Volume { get; init; }
    /// <summary>Updates of single folders, since the program started, in which some folder could not be read.</summary>
    public int UpdateProblems { get; init; }
    /// <summary>Change notifications are relied on, so complete scans are rare: see <see cref="NotificationTrust"/>.</summary>
    public bool NotificationsTrusted { get; init; }
    /// <summary>Why they are trusted or not. No names or paths.</summary>
    public string TrustReason { get; init; } = "";
    /// <summary>True while changed folders are only collected, because nobody is looking: see <see cref="IndexService.SetAttention"/>.</summary>
    public bool Resting { get; init; }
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

    /// <summary>What changed is written to disk this long after the first change not yet saved.</summary>
    public TimeSpan SaveDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The small part of an index is put together with the large one when it holds more entries than one
    /// part in this many of the archive, but never for fewer than <see cref="MergeMinimum"/> and always
    /// beyond <see cref="MergeMaximum"/>. Until then a change costs what changed; putting the parts
    /// together costs as much as building the index and writes the whole index file, so it must be rare.
    /// </summary>
    public int MergeFraction { get; set; } = 8;

    public int MergeMinimum { get; set; } = 20_000;

    public int MergeMaximum { get; set; } = 250_000;

    /// <summary>
    /// The parts of an index are not put together again before this time has passed, however much
    /// changes. The size of the small part is the size of the folders that changed, so folders that
    /// change all day would otherwise fill it again at once, each time. Only a small part
    /// <see cref="MergeAnywayFactor"/> times over the limit does not wait.
    /// </summary>
    public TimeSpan MergeMinGap { get; set; } = TimeSpan.FromHours(1);

    public int MergeAnywayFactor { get; set; } = 4;

    /// <summary>After work that used much memory for a short time, ask the runtime to give it back.</summary>
    public bool ReleaseMemory { get; set; } = true;

    public int MergeLimit(int entries) =>
        Math.Clamp(entries / Math.Max(1, MergeFraction), MergeMinimum, Math.Max(MergeMinimum, MergeMaximum));

    /// <summary>True when an index with this much in its small part should have its parts put together now.</summary>
    /// <param name="sinceLastMerge">Null when they were never put together since the program started.</param>
    public bool ShouldMerge(int entries, int pendingChanges, TimeSpan? sinceLastMerge)
    {
        long limit = MergeLimit(entries);
        if (pendingChanges <= limit) return false;
        return sinceLastMerge is not TimeSpan since || since >= MergeMinGap || pendingChanges > limit * Math.Max(1, MergeAnywayFactor);
    }
}

/// <summary>
/// What can be searched right now: the index of every root, plus what is needed to turn a result into a
/// real path. Immutable: every update publishes a new view, which shares with the one before everything
/// that did not change. Entry ids belong to one view.
/// </summary>
public sealed class CatalogView
{
    readonly RootConfig[] _roots;
    readonly ArchiveIndex[] _indexes;
    readonly int[] _firstId;            // ids of root r: _firstId[r] .. _firstId[r + 1] - 1

    /// <param name="roots">Roots in configuration order.</param>
    /// <param name="indexes">The index of each root, in the same order.</param>
    public CatalogView(RootConfig[] roots, ArchiveIndex[] indexes)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(indexes);
        if (roots.Length != indexes.Length) throw new ArgumentException("One index for each root.");
        _roots = roots;
        _indexes = indexes;
        _firstId = new int[roots.Length + 1];
        long entries = 0;
        for (int r = 0; r < roots.Length; r++)
        {
            _firstId[r + 1] = checked(_firstId[r] + indexes[r].IdLimit);
            entries += indexes[r].Count + 1;
        }
        EntryCount = (int)Math.Min(entries, int.MaxValue);
    }

    public static CatalogView Empty { get; } = new([], []);

    public int RootCount => _roots.Length;

    /// <summary>Entries that can be found, the roots themselves included.</summary>
    public int EntryCount { get; }

    int RootIndexOf(int id)
    {
        if (id < 0 || id >= _firstId[^1]) throw new ArgumentOutOfRangeException(nameof(id));
        int position = Array.BinarySearch(_firstId, id);
        if (position < 0) return ~position - 1;
        while (position < _roots.Length - 1 && _firstId[position + 1] == id) position++;
        return position;
    }

    /// <summary>The configured root an entry belongs to.</summary>
    public RootConfig RootOf(int id) => _roots[RootIndexOf(id)];

    /// <summary>The id in this view of an entry of the index of a root.</summary>
    public int IdOf(int root, int idInIndex) => _firstId[root] + idInIndex;

    public bool IsRoot(int id) => id == _firstId[RootIndexOf(id)];

    public string GetName(int id)
    {
        int r = RootIndexOf(id);
        return _indexes[r].GetName(id - _firstId[r]);
    }

    public bool IsDirectory(int id)
    {
        int r = RootIndexOf(id);
        return _indexes[r].IsDirectory(id - _firstId[r]);
    }

    /// <summary>Real path of an entry on this computer.</summary>
    public string FullPathOf(int id)
    {
        int r = RootIndexOf(id);
        int local = id - _firstId[r];
        return local == 0 ? _roots[r].Path : Path.Join(_roots[r].Path, _indexes[r].RelativePathOf(local, Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Names from the root label down to the entry. Without <paramref name="includeRootLabel"/> the label
    /// is left out, unless the entry is the root itself.
    /// </summary>
    public List<string> DisplayPartsOf(int id, bool includeRootLabel)
    {
        int r = RootIndexOf(id);
        int local = id - _firstId[r];
        var parts = _indexes[r].RelativeNames(local);
        if (includeRootLabel || local == 0) parts.Insert(0, _indexes[r].Label);
        return parts;
    }

    /// <summary>Path for display: labels and names joined by <paramref name="separator"/>.</summary>
    public string DisplayPathOf(int id, string separator, bool includeRootLabel) =>
        string.Join(separator, DisplayPartsOf(id, includeRootLabel));

    /// <summary>
    /// Finds the best entries of all roots, by the rules of <see cref="NameIndex.Search"/>. With equal
    /// scores the root listed first in the configuration comes first, and inside a root the order is the
    /// one of a complete scan.
    /// </summary>
    /// <param name="usage">Null, or the number of recent uses of some entries, by entry id of this view.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public List<Hit> Search(string query, int max, IReadOnlyDictionary<int, int>? usage = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegative(max);
        ct.ThrowIfCancellationRequested();
        var words = NameIndex.ParseQuery(query);
        if (words.Length == 0 || max == 0 || _roots.Length == 0) return [];
        var parsed = new SearchQuery(words);
        var all = new List<(int Score, int Root, int Rank, int Id)>();
        for (int r = 0; r < _roots.Length; r++)
        {
            Dictionary<int, int>? mine = null;
            if (usage is { Count: > 0 })
            {
                foreach (var (id, uses) in usage)
                    if (id >= _firstId[r] && id < _firstId[r + 1]) (mine ??= [])[id - _firstId[r]] = uses;
            }
            var found = _indexes[r].Search(parsed, max, mine, ct);
            for (int i = 0; i < found.Count; i++) all.Add((found[i].Score, r, i, _firstId[r] + found[i].Id));
        }
        if (_roots.Length > 1)
            all.Sort(static (a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Root != b.Root ? a.Root.CompareTo(b.Root) : a.Rank.CompareTo(b.Rank));
        var hits = new List<Hit>(Math.Min(max, all.Count));
        for (int i = 0; i < all.Count && i < max; i++) hits.Add(new Hit(all[i].Id, all[i].Score));
        return hits;
    }

    /// <summary>Searches, and only when nothing is found tries once more with typos corrected.</summary>
    public SearchResult SearchWithCorrection(string query, int max, IReadOnlyDictionary<int, int>? usage = null, CancellationToken ct = default)
    {
        var hits = Search(query, max, usage, ct);
        if (hits.Count > 0 || max == 0) return new SearchResult(hits, null);
        string? corrected = Correct(query, ct);
        if (corrected is null) return new SearchResult(hits, null);
        hits = Search(corrected, max, usage, ct);
        return new SearchResult(hits, hits.Count > 0 ? corrected : null);
    }

    /// <summary>The query with typos corrected, by the rules of <see cref="NameIndex.Correct"/> over the names of all roots; null when there is nothing to correct.</summary>
    public string? Correct(string query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var vocabularies = new List<IEnumerable<KeyValuePair<string, int>>>();
        bool collected = false;
        return Correction.Correct(query,
            (parsed, t) =>
            {
                foreach (var index in _indexes)
                    if (index.Occurs(parsed.Words[t], parsed.Sigs[t], ct)) return true;
                if (!collected)
                {
                    foreach (var index in _indexes) index.AddVocabularies(vocabularies);
                    collected = true;
                }
                return false;
            },
            vocabularies, ct);
    }
}

/// <summary>
/// Keeps one index per configured root and the view that searches them all. Each root is scanned, judged
/// and saved on its own, so a root that is offline never affects the others. Thread-safe.
///
/// Three things change the index of a root:
/// a complete scan, judged as a whole by rule 3 before it changes anything;
/// the first indexing, whose findings are searchable while it goes on and are kept apart from complete
/// indexes (in memory by a flag, on disk in another file) so that they are never taken for one;
/// and updates of single folders, which only start from a complete index and can never remove more
/// than one complete scan would be allowed to.
///
/// An index has a large part that is not touched and a small part with what changed
/// (<see cref="ArchiveIndex"/>). An update of single folders, and a complete scan that finds little
/// changed, only write to the small part: what they cost depends on what changed. The two parts are put
/// together when the small one has grown (<see cref="CatalogOptions.MergeLimit"/>).
/// </summary>
public sealed class Catalog
{
    /// <summary>Folders remembered for reading again after a complete scan; beyond this they are not tracked one by one.</summary>
    const int MaxTouched = 5000;

    sealed class Root(RootConfig config, int number, NameFilter filter)
    {
        public readonly RootConfig Config = config;
        public readonly int Number = number;
        public readonly NameFilter Filter = filter;
        public readonly ArchiveIndex Nothing = ArchiveIndex.Empty(config.Label);
        public readonly SnapshotGuard Guard = new();
        public readonly Lock ScanGate = new();
        public readonly Lock UpdateGate = new();    // held by whoever replaces Index with one made from it
        public readonly BlockedReaders Blocked = new();
        public ArchiveIndex? Index;
        public bool IsPartial;                  // Index comes from a first indexing that is not finished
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
        public byte[]? FileHash;                // SHA-256 of the index file, when it holds the large part of Index
        public bool Unsaved;                    // something of Index is not on disk
        public long UnsavedSince;
        public bool ScanRequested;              // the exclusions changed: a complete scan must bring back what is no longer excluded
        public List<string>? Touched;           // folders updated while a complete scan was running
        public int FolderUpdates;
        public DateTime? LastFolderUpdateUtc;
        public int Merges;
        public long? LastMergeTicks;
        public VolumeFacts? Volume;
        public int UpdateProblems;

        public string Name => "archive " + Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    readonly Root[] _roots;
    readonly string _dataDirectory;
    readonly IDirectoryLister _lister;
    readonly TimeProvider _time;
    readonly Action<string> _log;
    readonly CatalogOptions _options;
    readonly Lock _gate = new();
    readonly Lock _stateGate = new();
    CatalogView _view = CatalogView.Empty;
    bool _quiet = true;         // nobody is looking until someone says so
    int _releasePending;

    /// <param name="roots">Roots in configuration order: with equal scores, earlier roots come first in results.</param>
    /// <param name="dataDirectory">Folder for the index files. Created when missing.</param>
    /// <param name="filter">The names left out everywhere. The folders left out of each root are taken from its configuration.</param>
    /// <param name="log">Receives short messages without file, folder or archive names.</param>
    public Catalog(IEnumerable<RootConfig> roots, string dataDirectory, NameFilter filter,
        IDirectoryLister? lister = null, TimeProvider? timeProvider = null, Action<string>? log = null, CatalogOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        ArgumentNullException.ThrowIfNull(filter);
        var list = roots.ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in list)
        {
            if (!AppConfig.IsValidId(root.Id)) throw new ArgumentException($"Invalid root id '{root.Id}'.", nameof(roots));
            if (!ids.Add(root.Id)) throw new ArgumentException($"Duplicate root id '{root.Id}'.", nameof(roots));
            if (string.IsNullOrEmpty(root.Label)) throw new ArgumentException($"Root '{root.Id}' has no label.", nameof(roots));
            if (string.IsNullOrEmpty(root.Path)) throw new ArgumentException($"Root '{root.Id}' has no path.", nameof(roots));
        }
        _roots = list.Select((r, i) => new Root(r, i + 1, r.ExcludeFolders is { Count: > 0 } ? filter.WithFolders(r.ExcludeFolders) : filter)).ToArray();
        _dataDirectory = dataDirectory;
        _lister = lister ?? FileSystemLister.Instance;
        _time = timeProvider ?? TimeProvider.System;
        _log = log ?? (_ => { });
        _options = options ?? new CatalogOptions();
        Scanner = new DirectoryScanner(_lister, filter, _time, _options.Walk);
        lock (_gate) Publish();
    }

    /// <summary>Raised, on the thread that made the change, after a new view or a new status is available.</summary>
    public event Action? Changed;

    public DirectoryScanner Scanner { get; }

    /// <summary>The index to search right now. Keep the reference for the whole operation: ids belong to one view.</summary>
    public CatalogView Current => Volatile.Read(ref _view);

    public IReadOnlyList<string> RootIds => _roots.Select(r => r.Config.Id).ToArray();

    /// <summary>Folder where the index files are written.</summary>
    public string DataDirectory => _dataDirectory;

    /// <summary>The rules for what is left out of a root: the names valid everywhere and the folders of that root.</summary>
    public NameFilter FilterOf(string rootId) => Find(rootId).Filter;

    /// <summary>The large part of the index of a root, as of the last time the two parts were put together.</summary>
    public string IndexFilePath(string rootId) => Path.Combine(_dataDirectory, $"index-{rootId}.bin");

    /// <summary>What changed since the index file was written.</summary>
    public string ChangesFilePath(string rootId) => Path.Combine(_dataDirectory, $"changes-{rootId}.bin");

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
        new(r.Config.Id, r.Config.Label, r.State, r.Index?.Count ?? 0, r.IndexTimeUtc, r.LastScanDuration,
            r.Failed + r.TimedOut, r.IsScanning)
        {
            Number = r.Number,
            Kind = r.Config.Kind,
            Mode = r.Config.Mode,
            HasCompleteIndex = r.Index is not null && !r.IsPartial,
            ScanElapsed = r.IsScanning || r.Index is null || r.IsPartial ? r.ScanElapsed : TimeSpan.Zero,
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
            PendingChanges = r.Index?.PendingChanges ?? 0,
            ChangedFolders = r.Index?.ChangedFolders ?? 0,
            Merges = r.Merges,
            Volume = r.Volume,
            UpdateProblems = r.UpdateProblems,
        };

    Root Find(string rootId) =>
        _roots.FirstOrDefault(r => r.Config.Id == rootId) ?? throw new ArgumentException($"Unknown root '{rootId}'.", nameof(rootId));

    DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The content of the index of a root as a plain list, as a complete scan would give it; null when
    /// nothing is known yet. It costs as much as the archive is large: for tests and diagnostics.
    /// </summary>
    public RootSnapshot? ToSnapshot(string rootId)
    {
        var root = Find(rootId);
        ArchiveIndex? index;
        DateTime time;
        lock (_gate)
        {
            index = root.Index;
            time = root.IndexTimeUtc ?? UtcNow;
        }
        return index?.ToSnapshot(root.Config.Path, time);
    }

    /// <summary>
    /// True, once, when the saved index of a root was made with other exclusions: a complete scan is
    /// needed soon to bring back what is no longer excluded.
    /// </summary>
    public bool TakeScanRequest(string rootId)
    {
        var root = Find(rootId);
        lock (_gate)
        {
            bool requested = root.ScanRequested;
            root.ScanRequested = false;
            return requested;
        }
    }

    /// <summary>
    /// Loads what was saved for every root, so searching works before any scan: the index of the last
    /// complete scan with the changes saved after it, or else the findings of a first indexing that was
    /// interrupted.
    ///
    /// An index saved with other exclusions is brought in line with the ones in use now: what they leave
    /// out is taken away at once. So a smaller count after the user excluded something is not, for rule 3,
    /// a drop to be suspicious of; anything else that is missing still is.
    /// </summary>
    public void LoadSaved()
    {
        bool any = false;
        var state = ScanStateFile.Load(StateFilePath);
        foreach (var root in _roots)
        {
            string id = root.Config.Id;
            var index = SnapshotFile.TryLoadIndex(IndexFilePath(id), root.Config.Path, root.Config.Label, out byte[]? hash, out DateTime savedAtUtc);
            if (index is null && SnapshotFile.TryLoad(IndexFilePath(id), root.Config.Path, out hash) is { } snapshot)
            {
                // A file that is good but not in the order of a scan: read the slow way, which puts it in order.
                try
                {
                    index = ArchiveIndex.FromSnapshot(root.Config.Label, snapshot);
                    savedAtUtc = snapshot.ScannedAtUtc;
                }
                catch (ArgumentException)
                {
                    // Two entries of a folder with the same name: not a list this program wrote.
                }
            }
            if (index is not null)
            {
                int baseline = index.Count, removed = 0;
                bool unsaved = false, scanRequested = false;
                if (ChangesFile.TryLoad(ChangesFilePath(id), hash) is { } saved && index.WithSavedChanges(saved.Listings) is { } changed)
                {
                    index = changed;
                    baseline = Math.Max(saved.Baseline, 0);
                    removed = saved.RemovedSinceBaseline;
                }
                state.Roots.TryGetValue(id, out var known);
                if (known is not null && !string.Equals(known.Path, root.Config.Path, StringComparison.OrdinalIgnoreCase)) known = null;
                if (known?.Exclusions != root.Filter.Signature)
                {
                    var filter = root.Filter;
                    var allowed = index.Without((path, _) => filter.IsExcludedEntry(path));
                    if (!ReferenceEquals(allowed, index))
                    {
                        _log($"{root.Name}: {index.Count - allowed.Count} entries left out by the exclusions in use now");
                        index = allowed;
                        hash = null;
                        baseline = index.Count;
                        removed = 0;
                        unsaved = true;
                    }
                    // Noted at once, so that the next start does not do this work again; the scan that brings
                    // back what is no longer excluded stays due until one has ended.
                    scanRequested = known?.Exclusions is not null;
                    NoteExclusions(root, savedAtUtc, scanRequested);
                }
                else
                {
                    scanRequested = known!.NeedsScan;
                }
                lock (_gate)
                {
                    if (root.Index is not null) continue;        // a scan was faster
                    root.Index = index;
                    root.IsPartial = false;
                    root.IndexTimeUtc = savedAtUtc;
                    if (known is not null)
                    {
                        if (known.LastFullUtc > savedAtUtc && known.LastFullUtc <= UtcNow) root.IndexTimeUtc = known.LastFullUtc;
                        if (known.Seconds is >= 0 and < 1e7) root.LastScanDuration = TimeSpan.FromSeconds(known.Seconds);
                    }
                    root.State = RootState.UpToDate;
                    root.Baseline = baseline;
                    root.RemovedSinceBaseline = removed;
                    root.FileHash = hash;
                    root.Unsaved = unsaved;
                    root.UnsavedSince = Environment.TickCount64;
                    root.ScanRequested = scanRequested;
                    Publish();
                    any = true;
                }
                _log($"{root.Name}: loaded saved index, {index.Count} entries, {index.PendingChanges} of them from changes saved after it");
                continue;
            }
            var partial = PartialFile.TryLoad(PartialFilePath(id), root.Config.Path, root.Filter.Signature, UtcNow);
            if (partial is null) continue;
            var tree = FolderTree.FromSnapshot(partial.Snapshot, partial.Unread);
            var found = ArchiveIndex.FromSnapshot(root.Config.Label, partial.Snapshot);
            lock (_gate)
            {
                if (root.Index is not null) continue;
                root.Index = found;
                root.IsPartial = true;
                root.ResumeTree = tree;
                root.ElapsedBefore = root.ScanElapsed = partial.Elapsed;
                root.ScanEntries = partial.Snapshot.Count;
                Publish();
                any = true;
            }
            _log($"{root.Name}: loaded unfinished first indexing, {partial.Snapshot.Count} entries");
        }
        if (!any) return;
        ReleaseMemory();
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
            ArchiveIndex? previous;
            FolderTree tree;
            TimeSpan elapsedBefore;
            lock (_gate)
            {
                previous = root.IsPartial ? null : root.Index;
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
                var walk = new TreeWalk(_lister, root.Filter, root.Config.Path, tree, previous, _options.Walk, root.Blocked);
                foreach (int folder in tree.PendingByLevel()) walk.Enqueue(folder);
                var progress = new ScanProgress(this, root, walk, watch, elapsedBefore, first);
                var end = walk.Run(ct, progress.Tick);
                progress.Tick();
                if (walk.Volume is not null)
                    lock (_gate) root.Volume = walk.Volume;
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
            var index = ArchiveIndex.FromSnapshot(root.Config.Label, snapshot);
            lock (catalog._gate)
            {
                root.Index = index;
                root.IsPartial = true;
                catalog.Publish();
            }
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
                    new PartialScan(snapshot, unread ?? new byte[snapshot.Count], elapsedBefore + watch.Elapsed, root.Filter.Signature));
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

    /// <summary>
    /// A complete scan ended: judge it by rule 3 and put it in use. What differs from the index in use is
    /// applied as changes to its small part when it is little; otherwise a new index is built.
    /// </summary>
    ScanOutcome Apply(Root root, FolderTree tree, TreeWalk walk, TimeSpan duration, bool first)
    {
        ScanOutcome outcome;
        bool rebuilt = false;
        DateTime now = UtcNow;
        lock (root.UpdateGate)
        {
            // What is compared and replaced is the complete index in use now: it may have been updated
            // folder by folder while this scan ran. An unfinished first indexing is never a term of comparison.
            ArchiveIndex? live;
            lock (_gate)
            {
                live = root.IsPartial ? null : root.Index;
                root.LastScanDuration = duration;
                switch (root.Guard.Evaluate(live?.Count, tree.Count))
                {
                    case GuardDecision.KeepPreviousDropNotConfirmed:
                        root.State = RootState.DropNotConfirmed;
                        return ScanOutcome.KeptPreviousDropNotConfirmed;
                    case GuardDecision.KeepPreviousEmpty:
                        root.State = RootState.EmptyNotAccepted;
                        return ScanOutcome.KeptPreviousEmpty;
                }
            }

            ArchiveIndex? next = null;
            if (live is not null)
            {
                // Beyond this much difference a new index from the tree costs less than noting the changes.
                long limit = (long)_options.MergeLimit(live.Count) * Math.Max(1, _options.MergeAnywayFactor);
                var changes = live.ChangesTo(tree, (int)Math.Clamp(limit - live.PendingChanges, 0, int.MaxValue));
                if (changes is { Count: 0 }) next = live;       // same entries: keep the index and the ids as they are
                else if (changes is not null) next = live.Apply(changes);
                if (next is not null && !ReferenceEquals(next, live) && ShouldMerge(root, next))
                {
                    next = next.Merged();
                    rebuilt = true;
                }
            }
            if (next is null)
            {
                next = ArchiveIndex.FromSnapshot(root.Config.Label, tree.ToSnapshot(root.Config.Path, now, out _));
                rebuilt = true;
            }

            lock (_gate)
            {
                root.State = RootState.UpToDate;
                root.IndexTimeUtc = now;
                root.Failed = walk.Failed;
                root.TimedOut = walk.TimedOut;
                root.Denied = walk.Denied;
                root.TooDeep = walk.TooDeep;
                root.LimitReached = walk.LimitReached;
                root.ErrorKinds = Describe(walk.ErrorKinds, null);
                root.Baseline = next.Count;
                root.RemovedSinceBaseline = 0;
                root.HeldBack = false;
                root.ElapsedBefore = TimeSpan.Zero;
                if (ReferenceEquals(next, live))
                {
                    outcome = ScanOutcome.Unchanged;
                }
                else
                {
                    root.Index = next;
                    root.IsPartial = false;
                    if (rebuilt)
                    {
                        root.FileHash = null;
                        if (live is not null) Merged(root);
                    }
                    MarkUnsaved(root);
                    Publish();
                    outcome = ScanOutcome.Updated;
                }
            }
            // A scan is rare: what it changed goes to disk at once, the large file only when it was built again.
            if (outcome == ScanOutcome.Updated) Save(root);
        }
        if (first) TryDelete(PartialFilePath(root.Config.Id));
        SaveState(root, now, duration);
        if (rebuilt) ReleaseMemory();
        return outcome;
    }

    /// <summary>
    /// Reads again the given folders of a root and applies what changed. Only the listed folders are read,
    /// plus the folders that turn out to be new; with <paramref name="alsoSubfolders"/>, also up to that
    /// many known folders inside them. A path that is not a known folder stands for the closest known
    /// folder above it.
    ///
    /// The cost depends on the folders read and on what changed in them, not on the size of the archive:
    /// the index is looked at through <see cref="FolderTree.OverIndex"/> and only its small part is written.
    ///
    /// Rule 3 holds here as for a complete scan. Nothing is applied when the root cannot be read or shows
    /// no entries at all, and since the last complete scan these updates may remove, all together, no more
    /// than what one complete scan is allowed to lose: beyond that the change waits for a complete scan.
    /// </summary>
    /// <param name="replacedPaths">
    /// Paths where something was removed or renamed away. If a folder with that path is in the index and
    /// is there on disk, it may be another folder with the same name: it is read with everything known
    /// below it, so that nothing of the old one stays.
    /// </param>
    public UpdateOutcome UpdateFolders(string rootId, IReadOnlyCollection<string> fullPaths, CancellationToken ct = default, int alsoSubfolders = 0,
        IReadOnlyCollection<string>? replacedPaths = null)
    {
        var root = Find(rootId);
        ArgumentNullException.ThrowIfNull(fullPaths);
        bool merged = false;
        UpdateOutcome outcome;
        lock (root.UpdateGate)
        {
            ArchiveIndex? before;
            lock (_gate) before = root.IsPartial ? null : root.Index;
            if (before is null) return UpdateOutcome.NotReady;
            try
            {
                var tree = FolderTree.OverIndex(before);
                var walk = new TreeWalk(_lister, root.Filter, root.Config.Path, tree, null, _options.Walk, root.Blocked, update: true)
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
                foreach (var path in replacedPaths ?? [])
                {
                    if (!PathScope.Contains(root.Config.Path, path)) continue;
                    string relative = path[Math.Min(path.Length, Path.TrimEndingDirectorySeparator(root.Config.Path).Length)..];
                    var names = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
                    int node = tree.FindClosestFolder(names);
                    // Only when the path itself is a folder of the index: a removed file is settled by reading its folder.
                    if (names.Length > 0 && tree.PathNames(node).Count == names.Length) walk.EnqueueDeep(node);
                    else walk.Enqueue(node);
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

                lock (_gate)
                {
                    root.FolderUpdates++;
                    root.LastFolderUpdateUtc = UtcNow;
                    if (walk.Failed + walk.TimedOut > 0) root.UpdateProblems++;
                    if (!ReferenceEquals(root.Index, before) || root.IsPartial) return UpdateOutcome.Superseded;
                    if (root.IsScanning)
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
                        outcome = UpdateOutcome.Updated;
                    }
                }
                if (outcome == UpdateOutcome.Updated)
                {
                    var next = before.Apply(tree.TakeChanges());
                    if (ReferenceEquals(next, before)) return UpdateOutcome.Unchanged;
                    if (ShouldMerge(root, next))
                    {
                        next = next.Merged();
                        merged = true;
                    }
                    lock (_gate)
                    {
                        root.Index = next;
                        root.RemovedSinceBaseline += walk.Removed;
                        if (merged)
                        {
                            root.FileHash = null;
                            Merged(root);
                        }
                        MarkUnsaved(root);
                        Publish();
                    }
                    if (merged) Save(root);
                }
                _log($"{root.Name}: folder update {outcome}, folders {walk.FoldersRead}, added {walk.Added}, removed {walk.Removed}, " +
                     $"failed {walk.Failed + walk.TimedOut}" + (merged ? ", parts put together" : ""));
            }
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
            {
                _log($"{root.Name}: folder update Failed, {e.GetType().Name}");
                return UpdateOutcome.Failed;
            }
        }
        if (merged) ReleaseMemory();
        Changed?.Invoke();
        return outcome;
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

    bool ShouldMerge(Root root, ArchiveIndex index)
    {
        long? last;
        lock (_gate) last = root.LastMergeTicks;
        return _options.ShouldMerge(index.Count, index.PendingChanges, last is long ticks ? TimeSpan.FromMilliseconds(Environment.TickCount64 - ticks) : null);
    }

    /// <summary>Gate held.</summary>
    static void Merged(Root root)
    {
        root.Merges++;
        root.LastMergeTicks = Environment.TickCount64;
    }

    /// <summary>Gate held.</summary>
    static void MarkUnsaved(Root root)
    {
        if (!root.Unsaved) root.UnsavedSince = Environment.TickCount64;
        root.Unsaved = true;
    }

    /// <summary>
    /// Writes what is not on disk yet, when it has been waiting for a while or at once with
    /// <paramref name="force"/>: small updates do not write a file each time. Only what changed since the
    /// index file is written, in its own small file; the index file itself is written when the two parts
    /// of the index have just been put together.
    /// </summary>
    /// <returns>True when there are still changes waiting to be saved.</returns>
    public bool SaveIfDue(string rootId, bool force = false)
    {
        var root = Find(rootId);
        lock (_gate)
        {
            if (!root.Unsaved || root.IsPartial || root.Index is null) return false;
            if (!force && Environment.TickCount64 - root.UnsavedSince < (long)_options.SaveDelay.TotalMilliseconds) return true;
        }
        lock (root.UpdateGate) Save(root);
        lock (_gate) return root.Unsaved;
    }

    /// <summary>Writes everything that is not saved yet. Call before the program ends.</summary>
    public void Flush()
    {
        foreach (var root in _roots) SaveIfDue(root.Config.Id, force: true);
    }

    /// <summary>
    /// Puts the two parts of the index of a root together now, whatever their size, and writes the
    /// index file. The program does it by itself when the small part has grown: see <see cref="CatalogOptions.MergeLimit"/>.
    /// </summary>
    public void MergeNow(string rootId)
    {
        var root = Find(rootId);
        lock (root.UpdateGate)
        {
            lock (_gate)
            {
                if (root.Index is not { PendingChanges: > 0 } index || root.IsPartial) return;
                root.FileHash = null;
                MarkUnsaved(root);
            }
            Save(root);
        }
        ReleaseMemory();
        Changed?.Invoke();
    }

    /// <summary>The update gate of the root is held, so the index cannot change meanwhile.</summary>
    void Save(Root root)
    {
        ArchiveIndex? index;
        byte[]? hash;
        DateTime time;
        int baseline, removed;
        lock (_gate)
        {
            index = root.Index;
            if (index is null || root.IsPartial || !root.Unsaved) return;
            hash = root.FileHash;
            time = root.IndexTimeUtc ?? UtcNow;
            baseline = root.Baseline;
            removed = root.RemovedSinceBaseline;
        }
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            if (hash is null)
            {
                // The index file does not hold the large part: write it, with nothing left in the small one.
                if (index.PendingChanges > 0)
                {
                    index = index.Merged();
                    lock (_gate)
                    {
                        root.Index = index;
                        Merged(root);
                        Publish();
                    }
                }
                hash = SnapshotFile.Save(IndexFilePath(root.Config.Id), root.Config.Path, time, index);
                // The changes file named the old index file: with the new one it would be ignored anyway.
                TryDelete(ChangesFilePath(root.Config.Id));
            }
            else
            {
                ChangesFile.Save(ChangesFilePath(root.Config.Id), hash, new SavedChanges(index.PendingListings(), baseline, removed));
            }
            lock (_gate)
            {
                root.FileHash = hash;
                root.Unsaved = false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log($"{root.Name}: index not saved, {e.GetType().Name}");
            lock (_gate) root.UnsavedSince = Environment.TickCount64;      // tried again after the usual delay
        }
    }

    /// <summary>Records that the saved index of a root now follows the exclusions in use.</summary>
    void NoteExclusions(Root root, DateTime indexTimeUtc, bool needsScan)
    {
        try
        {
            lock (_stateGate)
            {
                Directory.CreateDirectory(_dataDirectory);
                var state = ScanStateFile.Load(StateFilePath);
                if (!state.Roots.TryGetValue(root.Config.Id, out var entry) || !string.Equals(entry.Path, root.Config.Path, StringComparison.OrdinalIgnoreCase))
                    state.Roots[root.Config.Id] = entry = new ScanStateFile.Entry { Path = root.Config.Path, LastFullUtc = indexTimeUtc, Seconds = -1 };
                entry.Exclusions = root.Filter.Signature;
                entry.NeedsScan = needsScan;
                state.Save(StateFilePath);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log($"{root.Name}: scan state not saved, {e.GetType().Name}");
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
                state.Roots[root.Config.Id] = new ScanStateFile.Entry
                {
                    Path = root.Config.Path,
                    LastFullUtc = lastFullUtc,
                    Seconds = duration.TotalSeconds,
                    Exclusions = root.Filter.Signature,
                };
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
    /// Tells the catalog whether this is a moment when a short pause disturbs nobody: the search window is
    /// closed. Memory that was used only for a while is given back to the system at such a moment.
    /// </summary>
    public void SetQuiet(bool quiet)
    {
        Volatile.Write(ref _quiet, quiet);
        if (quiet && Interlocked.Exchange(ref _releasePending, 0) == 1) ThreadPool.QueueUserWorkItem(_ => GiveBackMemory());
    }

    /// <summary>
    /// After a large part was built (program start, a scan that found much changed, a merge). Building or
    /// loading an index uses for a moment more memory than the index then keeps: the runtime would give
    /// it back in its own time, a program that sits in the background all day gives it back at once,
    /// unless someone is searching right now: then when the window closes.
    /// And the list of known words, which the first search with a typo needs, is made ready now, in the
    /// background, instead of making that search wait.
    /// </summary>
    void ReleaseMemory()
    {
        if (!_options.ReleaseMemory) return;
        ArchiveIndex?[] indexes;
        lock (_gate) indexes = _roots.Select(r => r.IsPartial ? null : r.Index).ToArray();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                foreach (var index in indexes) index?.PrepareCorrection();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                _log($"background preparation error, {e.GetType().Name}");
            }
            if (Volatile.Read(ref _quiet)) GiveBackMemory();
            else Volatile.Write(ref _releasePending, 1);
        });
    }

    static void GiveBackMemory()
    {
        // Stops the program for a moment (tens of milliseconds for a large index): only when nobody is looking.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>
    /// Puts in use a view of the indexes as they are now. Gate held. It costs nothing that depends on the
    /// size of the archives: the view only points to the index of each root.
    /// </summary>
    void Publish()
    {
        var configs = new RootConfig[_roots.Length];
        var indexes = new ArchiveIndex[_roots.Length];
        for (int r = 0; r < _roots.Length; r++)
        {
            configs[r] = _roots[r].Config;
            indexes[r] = _roots[r].Index ?? _roots[r].Nothing;
        }
        Volatile.Write(ref _view, new CatalogView(configs, indexes));
    }
}
