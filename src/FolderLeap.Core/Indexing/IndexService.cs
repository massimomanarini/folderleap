namespace FolderLeap.Core;

/// <summary>
/// Keeps a <see cref="Catalog"/> up to date in the background. For each root, one thread that mostly
/// sleeps and decides what to do next (<see cref="UpdateSchedule"/>): start a complete scan on a thread
/// of its own, or read again a few folders — the ones the file system reported as changed and the ones
/// of the first results of the last search. Notifications are never the only source of updates.
///
/// The program rests when nobody is looking: while the search window is closed the folders reported as
/// changed are only collected, and read every few minutes (<see cref="IndexServiceOptions.RestingDelay"/>);
/// they are read at once when the window opens, and as they come while it is open
/// (<see cref="SetAttention"/>).
/// </summary>
public sealed class IndexService : IDisposable
{
    const int BatchSize = 500;

    sealed class Worker
    {
        public required string RootId;
        public required string RootPath;
        public required NameFilter Filter;
        public UpdateMode Mode;
        public TimeOnly DailyTime;
        public Thread? Thread;
        public Thread? ScanThread;
        public readonly AutoResetEvent Wake = new(false);
        public readonly Lock Gate = new();
        // Everything below is read and written with Gate held.
        public bool AtProgramStart;
        public bool RefreshRequested;
        public bool ScanWanted;
        public bool ScanRunning;
        public DateTime? LastAttemptEndUtc;
        public int Failures;
        public readonly HashSet<string> Dirty = new(StringComparer.Ordinal);
        public readonly HashSet<string> Replaced = new(StringComparer.Ordinal);    // paths removed or renamed away: see Catalog.UpdateFolders
        public int ProblemsSeen;
        public long DirtySince;
        public List<string>? Freshen;
        public long FreshenAt;
        public readonly Dictionary<string, long> FreshenMemo = new(StringComparer.Ordinal);
        public long NextUpdate;
        public bool SaveCheck;
        public int Notifications;
        public string WatcherState = "off";
        public FileSystemWatcher? Watcher;
    }

    readonly Catalog _catalog;
    readonly IndexServiceOptions _options;
    readonly NameFilter _filter;
    readonly string _dataDirectory;
    readonly Action<string> _log;
    readonly TimeProvider _time;
    readonly ManualResetEvent _stop = new(false);
    readonly CancellationTokenSource _cancel = new();
    readonly List<Worker> _workers = [];
    DateTime _startUtc;
    bool _started, _disposed;
    volatile bool _looking;

    /// <param name="atProgramStart">
    /// False when the service replaces another one in a running program (after a change of settings):
    /// then archives that already have an index are not scanned at once, but when their turn comes.
    /// </param>
    public IndexService(Catalog catalog, IEnumerable<RootConfig> roots, NameFilter filter,
        IndexServiceOptions? options = null, Action<string>? log = null, TimeProvider? timeProvider = null, bool atProgramStart = true)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(filter);
        _catalog = catalog;
        _filter = filter;
        _dataDirectory = Path.GetFullPath(catalog.DataDirectory);
        _options = options ?? new IndexServiceOptions();
        _log = log ?? (_ => { });
        _time = timeProvider ?? TimeProvider.System;
        foreach (var root in roots)
            _workers.Add(new Worker
            {
                RootId = root.Id,
                RootPath = root.Path,
                Filter = root.ExcludeFolders is { Count: > 0 } ? filter.WithFolders(root.ExcludeFolders) : filter,
                Mode = root.Mode,
                DailyTime = root.DailyTime,
                AtProgramStart = atProgramStart,
            });
    }

    DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    /// <summary>Starts the background threads.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;
        _started = true;
        _startUtc = UtcNow;
        foreach (var worker in _workers)
        {
            worker.Thread = new Thread(() => Run(worker))
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "FolderLeap archive",
            };
            worker.Thread.Start();
        }
    }

    /// <summary>Scans completely now: one root, or all of them when <paramref name="rootId"/> is null. Works in every mode.</summary>
    public void RefreshNow(string? rootId = null)
    {
        if (_disposed) return;
        foreach (var worker in _workers)
        {
            if (rootId is not null && worker.RootId != rootId) continue;
            lock (worker.Gate)
                if (!worker.ScanRunning) worker.RefreshRequested = true;
            worker.Wake.Set();
        }
    }

    /// <summary>
    /// Says whether someone is looking at results right now: true when the search window opens, false
    /// when it closes. With true, what was collected is read at once, in the background: the call itself
    /// returns immediately and never waits for a disk.
    /// </summary>
    public void SetAttention(bool looking)
    {
        if (_disposed || _looking == looking) return;
        _looking = looking;
        _catalog.SetQuiet(!looking);
        if (!looking) return;
        foreach (var worker in _workers) worker.Wake.Set();
    }

    /// <summary>True while changed folders are read as they come, false while they are only collected.</summary>
    public bool HasAttention => _looking;

    /// <summary>Changes how a root is kept up to date, without restarting anything.</summary>
    public void SetSchedule(string rootId, UpdateMode mode, TimeOnly dailyTime)
    {
        if (_disposed) return;
        foreach (var worker in _workers)
        {
            if (worker.RootId != rootId) continue;
            lock (worker.Gate)
            {
                worker.Mode = mode;
                worker.DailyTime = dailyTime;
                worker.AtProgramStart = false;      // a choice made now is not a reason to scan at once
            }
            worker.Wake.Set();
        }
    }

    /// <summary>
    /// The user is looking at results in these folders: read them again shortly, so that something that
    /// has just arrived there shows up even when no notification came. A new request replaces the one
    /// before it. Does nothing for archives in manual mode or still at their first indexing.
    /// </summary>
    public void RequestFreshen(IEnumerable<string> folderPaths)
    {
        ArgumentNullException.ThrowIfNull(folderPaths);
        if (_disposed) return;
        var paths = folderPaths.ToList();
        foreach (var worker in _workers)
        {
            var mine = paths.Where(p => PathScope.Contains(worker.RootPath, p)).ToList();
            if (mine.Count == 0) continue;
            lock (worker.Gate)
            {
                if (worker.Mode == UpdateMode.Manual) continue;
                worker.Freshen = mine;
                worker.FreshenAt = Environment.TickCount64 + (long)_options.FreshenDelay.TotalMilliseconds;
            }
            worker.Wake.Set();
        }
    }

    /// <summary>The state of every root, with what only the service knows: mode, next complete scan, notifications.</summary>
    public List<RootStatus> GetStatuses()
    {
        var statuses = _catalog.GetStatuses();
        var now = UtcNow;
        for (int i = 0; i < statuses.Count; i++)
        {
            var worker = _workers.FirstOrDefault(w => w.RootId == statuses[i].Id);
            if (worker is null) continue;
            lock (worker.Gate)
            {
                DateTime? next = worker.ScanRunning || !_started ? null : NextScan(worker, statuses[i], now);
                if (next < now) next = now;
                statuses[i] = statuses[i] with
                {
                    Mode = worker.Mode,
                    NextCheckUtc = next,
                    Notifications = worker.WatcherState,
                    NotificationsTrusted = Trust(worker, statuses[i]).Trusted,
                    TrustReason = Trust(worker, statuses[i]).Reason,
                    NotificationsReceived = worker.Notifications,
                    FoldersWaiting = worker.Dirty.Count,
                    Resting = !_looking,
                };
            }
        }
        return statuses;
    }

    /// <summary>Gate held.</summary>
    DateTime? NextScan(Worker worker, RootStatus status, DateTime now)
    {
        if (worker.RefreshRequested) return DateTime.MinValue;
        var input = new ScheduleInput(worker.Mode, worker.DailyTime, status.State, status.HasCompleteIndex, status.IndexTimeUtc,
            status.LastScanDuration ?? TimeSpan.Zero, worker.LastAttemptEndUtc, worker.Failures, worker.AtProgramStart,
            worker.ScanWanted, _startUtc)
        {
            Trusted = Trust(worker, status).Trusted,
        };
        return UpdateSchedule.NextFullScan(input, _options, _time.LocalTimeZone, now);
    }

    /// <summary>Gate held. Whether the notifications of this archive are relied on right now, and why.</summary>
    static (bool Trusted, string Reason) Trust(Worker worker, RootStatus status) =>
        NotificationTrust.Evaluate(status.Volume, worker.WatcherState, worker.ScanWanted || status.UpdateHeldBack);

    void Run(Worker worker)
    {
        var token = _cancel.Token;
        WaitHandle[] handles = [_stop, worker.Wake];
        try
        {
            // The saved index was made with other exclusions: what is no longer excluded comes back with a scan.
            if (_catalog.TakeScanRequest(worker.RootId))
                lock (worker.Gate) worker.RefreshRequested = true;
        }
        catch (ArgumentException)
        {
        }
        while (!token.IsCancellationRequested)
        {
            try
            {
                var status = _catalog.GetStatus(worker.RootId);
                var now = UtcNow;
                long ticks = Environment.TickCount64;
                var wait = TimeSpan.FromHours(1);
                // Notifications are asked for only once the archive has shown that it answers: this thread
                // must never be the one that waits on an archive that does not.
                bool answers = status.IsScanning ? status.ScanFolders > 0 : status.HasCompleteIndex && status.State == RootState.UpToDate;
                if (!EnsureWatcher(worker, answers) && status.IsScanning) wait = TimeSpan.FromSeconds(5);
                bool startScan = false;
                List<string>? batch = null;
                List<string> replaced = [];
                int subfolders = 0;
                lock (worker.Gate)
                {
                    // A folder that could not be read in an update of single folders: only a complete scan settles it.
                    if (status.UpdateProblems != worker.ProblemsSeen)
                    {
                        worker.ProblemsSeen = status.UpdateProblems;
                        worker.ScanWanted = true;
                    }
                    if (!worker.ScanRunning)
                    {
                        DateTime? due = NextScan(worker, status, now);
                        if (due <= now)
                        {
                            startScan = true;
                            worker.ScanRunning = true;
                            worker.AtProgramStart = worker.RefreshRequested = worker.ScanWanted = false;
                        }
                        else if (due is DateTime time && time - now < wait)
                        {
                            wait = time - now;
                        }
                    }
                    if (!startScan && status.HasCompleteIndex && worker.Mode != UpdateMode.Manual)
                    {
                        long ready = long.MaxValue;
                        if (worker.Dirty.Count > 0) ready = worker.DirtySince + DirtyDelay;
                        if (worker.Freshen is not null) ready = Math.Min(ready, worker.FreshenAt);
                        if (ready != long.MaxValue)
                        {
                            ready = Math.Max(ready, worker.NextUpdate);
                            if (ticks >= ready) batch = TakeBatch(worker, ticks, out subfolders, replaced);
                            else wait = Shortest(wait, TimeSpan.FromMilliseconds(ready - ticks));
                        }
                    }
                    else if (worker.Mode == UpdateMode.Manual)
                    {
                        worker.Dirty.Clear();
                        worker.Replaced.Clear();
                        worker.Freshen = null;
                    }
                    if (worker.SaveCheck) wait = Shortest(wait, TimeSpan.FromMinutes(1));
                }

                if (startScan)
                {
                    StartScan(worker);
                    continue;
                }
                if (batch is { Count: > 0 })
                {
                    UpdateFolders(worker, batch, replaced, subfolders, token);
                    continue;
                }
                if (worker.SaveCheck && !_catalog.SaveIfDue(worker.RootId))
                    lock (worker.Gate) worker.SaveCheck = false;

                if (wait < TimeSpan.FromMilliseconds(1)) wait = TimeSpan.FromMilliseconds(1);
                if (WaitHandle.WaitAny(handles, wait) == 0) return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                _log($"archive worker error, {e.GetType().Name}");
                if (_stop.WaitOne(TimeSpan.FromMinutes(1))) return;
            }
        }
    }

    static TimeSpan Shortest(TimeSpan a, TimeSpan b) => a < b ? a : b;

    /// <summary>How long changed folders wait before they are read: a moment while someone is looking, minutes otherwise.</summary>
    long DirtyDelay => (long)(_looking ? _options.WatcherDebounce : _options.RestingDelay).TotalMilliseconds;

    /// <summary>The folders to read now. Gate held.</summary>
    List<string> TakeBatch(Worker worker, long ticks, out int subfolders, List<string> replaced)
    {
        var batch = new List<string>();
        subfolders = 0;
        if (worker.Freshen is { } freshen && ticks >= worker.FreshenAt)
        {
            worker.Freshen = null;
            if (worker.FreshenMemo.Count > 2000) worker.FreshenMemo.Clear();
            long memory = (long)_options.FreshenMemory.TotalMilliseconds;
            foreach (var path in freshen)
            {
                if (worker.FreshenMemo.TryGetValue(path, out long last) && ticks - last < memory) continue;
                worker.FreshenMemo[path] = ticks;
                batch.Add(path);
            }
            if (batch.Count > 0) subfolders = _options.FreshenSubfolders;
        }
        if (worker.Dirty.Count > 0 && ticks >= worker.DirtySince + DirtyDelay)
        {
            foreach (var path in worker.Dirty.Take(BatchSize).ToList())
            {
                worker.Dirty.Remove(path);
                batch.Add(path);
            }
            replaced.AddRange(worker.Replaced);
            worker.Replaced.Clear();
            // What is left has waited already: it goes with the next round, as soon as the time budget allows.
        }
        return batch;
    }

    void UpdateFolders(Worker worker, List<string> batch, List<string> replaced, int subfolders, CancellationToken token)
    {
        long started = Environment.TickCount64;
        var outcome = _catalog.UpdateFolders(worker.RootId, batch, token, subfolders, replaced);
        long ended = Environment.TickCount64;
        lock (worker.Gate)
        {
            // Reading folders, like scanning, takes at most one part in the factor of the mode.
            var cost = TimeSpan.FromMilliseconds(ended - started);
            worker.NextUpdate = ended + (long)_options.FolderUpdateGap(cost, worker.Mode).TotalMilliseconds;
            switch (outcome)
            {
                case UpdateOutcome.Updated:
                    worker.SaveCheck = true;
                    break;
                case UpdateOutcome.HeldBack:
                case UpdateOutcome.RootUnavailable:
                case UpdateOutcome.NotAnswering:
                case UpdateOutcome.Failed:
                    worker.ScanWanted = true;       // a complete scan decides, by rule 3, and finds what this update did not
                    break;
                case UpdateOutcome.Superseded:
                case UpdateOutcome.NotReady:
                    AddDirty(worker, batch);
                    foreach (var path in replaced) worker.Replaced.Add(path);
                    break;
            }
        }
    }

    /// <summary>Gate held.</summary>
    void AddDirty(Worker worker, IEnumerable<string> folders)
    {
        foreach (var folder in folders)
        {
            if (worker.Dirty.Count >= _options.MaxWaitingFolders)
            {
                // Too many to follow one by one: a complete scan covers them all.
                worker.Dirty.Clear();
                worker.Replaced.Clear();
                worker.ScanWanted = true;
                return;
            }
            if (worker.Dirty.Count == 0) worker.DirtySince = Environment.TickCount64;
            worker.Dirty.Add(folder);
        }
    }

    void StartScan(Worker worker)
    {
        var token = _cancel.Token;
        var thread = new Thread(() =>
        {
            ScanOutcome? outcome = null;
            try
            {
                outcome = _catalog.Scan(worker.RootId, token);
            }
            catch (OperationCanceledException)
            {
                // The program is closing.
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                _log($"scan thread error, {e.GetType().Name}");
                outcome = ScanOutcome.Failed;
            }
            List<string> touched = [];
            try
            {
                touched = _catalog.TakeTouchedFolders(worker.RootId);
            }
            catch (ArgumentException)
            {
            }
            lock (worker.Gate)
            {
                worker.ScanRunning = false;
                worker.LastAttemptEndUtc = UtcNow;
                worker.Failures = outcome == ScanOutcome.Failed ? worker.Failures + 1 : 0;
                // A request made while this scan was running is covered by it, except for the folders
                // that were updated in the meantime: those are read once more.
                if (outcome is not null) AddDirty(worker, touched);
            }
            if (!_disposed) worker.Wake.Set();
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "FolderLeap scan",
        };
        worker.ScanThread = thread;
        thread.Start();
    }

    /// <summary>Returns false when notifications are wanted and not there yet.</summary>
    bool EnsureWatcher(Worker worker, bool rootAnswers)
    {
        bool wanted;
        lock (worker.Gate) wanted = _options.UseWatchers && worker.Mode != UpdateMode.Manual;
        if (!wanted)
        {
            DisposeWatcher(Interlocked.Exchange(ref worker.Watcher, null));
            lock (worker.Gate) worker.WatcherState = "off";
            return true;
        }
        if (worker.Watcher is not null) return true;
        if (!rootAnswers) return false;
        try
        {
            if (!Directory.Exists(worker.RootPath)) return false;
            var watcher = new FileSystemWatcher(worker.RootPath)
            {
                IncludeSubdirectories = true,
                // Only names matter: content and timestamp changes are not reported at all.
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => OnChange(worker, e.FullPath);
            watcher.Deleted += (_, e) => OnChange(worker, e.FullPath, itselfToo: true);
            watcher.Renamed += (_, e) => OnRenamed(worker, e.OldFullPath, e.FullPath);
            watcher.Error += (_, _) => OnWatcherError(worker, watcher);
            watcher.EnableRaisingEvents = true;
            worker.Watcher = watcher;
            lock (worker.Gate) worker.WatcherState = "on";
            return true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException
                                      or PlatformNotSupportedException or InvalidOperationException)
        {
            bool isNew;
            lock (worker.Gate)
            {
                isNew = worker.WatcherState != e.GetType().Name;
                worker.WatcherState = e.GetType().Name;
            }
            if (isNew) _log($"archive {_workers.IndexOf(worker) + 1}: no change notifications, {e.GetType().Name}");
            return true;        // asked and refused: not asked again at every turn
        }
    }

    /// <summary>
    /// Tells the service that something was created, deleted or renamed under a root, as a file system
    /// notification does: the folder that contains it is read again shortly. Ignored when the path has an
    /// excluded name or lies in FolderLeap's own data folder. Null means "something, somewhere": a
    /// complete scan is brought forward, within the limits of the mode.
    /// </summary>
    public void ReportChange(string rootId, string? fullPath)
    {
        foreach (var worker in _workers)
            if (worker.RootId == rootId) OnChange(worker, fullPath);
    }

    /// <summary>As <see cref="ReportChange"/>, for something that was removed, or moved out of the root.</summary>
    public void ReportRemoved(string rootId, string fullPath)
    {
        foreach (var worker in _workers)
            if (worker.RootId == rootId) OnChange(worker, fullPath, itselfToo: true);
    }

    /// <summary>As <see cref="ReportChange"/>, for something that was renamed or moved inside the root.</summary>
    public void ReportRename(string rootId, string oldFullPath, string newFullPath)
    {
        foreach (var worker in _workers)
            if (worker.RootId == rootId) OnRenamed(worker, oldFullPath, newFullPath);
    }

    void OnRenamed(Worker worker, string oldFullPath, string newFullPath)
    {
        // The old path itself too, as for anything removed: if a folder with that name is there again when
        // the folders are read, it is another folder, and what the index knows inside the old one must not
        // stay. Such a folder is read with everything below it.
        OnChange(worker, oldFullPath, itselfToo: true);
        OnChange(worker, newFullPath);
    }

    void OnChange(Worker worker, string? fullPath, bool itselfToo = false)
    {
        if (_disposed) return;
        bool wake;
        if (fullPath is null)
        {
            lock (worker.Gate)
            {
                worker.Notifications++;
                worker.ScanWanted = true;
            }
            worker.Wake.Set();
            return;
        }
        if (_filter.IsExcluded(Path.GetFileName(fullPath.AsSpan()))) return;
        // The program's own index and log files: reacting to them would make every save cause more work.
        if (PathScope.Contains(_dataDirectory, fullPath)) return;
        string folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(fullPath)) ?? worker.RootPath;
        if (!PathScope.Contains(worker.RootPath, folder)) folder = worker.RootPath;
        // Nothing to do for what happens inside a folder that is left out, at any depth: on a whole disk
        // that is most of what changes all day.
        if (IsLeftOut(worker, fullPath)) return;
        lock (worker.Gate)
        {
            worker.Notifications++;
            if (worker.Mode == UpdateMode.Manual) return;
            wake = worker.Dirty.Count == 0;
            bool wanted = worker.ScanWanted;
            AddDirty(worker, [folder]);
            if (itselfToo && worker.Dirty.Count > 0 && worker.Replaced.Count < _options.MaxWaitingFolders)
                worker.Replaced.Add(Path.TrimEndingDirectorySeparator(fullPath));
            wake |= worker.ScanWanted != wanted;
        }
        if (wake) worker.Wake.Set();
    }

    bool IsLeftOut(Worker worker, string fullPath)
    {
        if (!PathScope.Contains(worker.RootPath, fullPath)) return false;
        string relative = fullPath[Math.Min(fullPath.Length, Path.TrimEndingDirectorySeparator(worker.RootPath).Length)..];
        var names = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        return names.Length > 0 && worker.Filter.IsExcludedPath(names);
    }

    void OnWatcherError(Worker worker, FileSystemWatcher watcher)
    {
        // Buffer overflow or the root went away: events were lost. Build a new watcher next time.
        if (_disposed) return;
        if (ReferenceEquals(Interlocked.CompareExchange(ref worker.Watcher, null, watcher), watcher)) DisposeWatcher(watcher);
        OnChange(worker, null);
    }

    static void DisposeWatcher(FileSystemWatcher? watcher)
    {
        if (watcher is null) return;
        // Not from inside its own callback.
        ThreadPool.QueueUserWorkItem(static w => { try { w.Dispose(); } catch (Exception) { } }, watcher, false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cancel.Cancel();
        _stop.Set();
        foreach (var worker in _workers)
        {
            try { Interlocked.Exchange(ref worker.Watcher, null)?.Dispose(); } catch (Exception) { }
        }
        // A scan saves what it found before it ends; a call that never returns is not waited for.
        var deadline = DateTime.UtcNow.AddSeconds(8);
        foreach (var worker in _workers)
        {
            worker.Thread?.Join(Remaining(deadline));
            worker.ScanThread?.Join(Remaining(deadline));
        }
        try
        {
            _catalog.Flush();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    static TimeSpan Remaining(DateTime deadline)
    {
        var left = deadline - DateTime.UtcNow;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }
}
