namespace FolderLeap.Core;

public sealed class IndexServiceOptions
{
    /// <summary>Shortest time between two periodic scans of a root.</summary>
    public TimeSpan MinScanInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The interval is at least this many times the duration of the last scan (20 = about 5% of the time).</summary>
    public int IntervalFactor { get; set; } = 20;

    /// <summary>File system notifications are collected for this long before a scan starts.</summary>
    public TimeSpan WatcherDebounce { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>A scan started by notifications never begins sooner than this after the previous one ended.</summary>
    public TimeSpan WatcherMinGap { get; set; } = TimeSpan.FromSeconds(10);

    public bool UseWatchers { get; set; } = true;
}

/// <summary>
/// Keeps a <see cref="Catalog"/> up to date in the background: one low-priority thread per root that
/// scans at start, then periodically, on request, and shortly after the file system reports a change.
/// Notifications only bring a scan forward; they are never the only source of updates.
/// </summary>
public sealed class IndexService : IDisposable
{
    sealed class Worker
    {
        public required string RootId;
        public required string Path;
        public Thread? Thread;
        public readonly AutoResetEvent Refresh = new(false);
        public readonly AutoResetEvent Dirty = new(false);
        public FileSystemWatcher? Watcher;
    }

    readonly Catalog _catalog;
    readonly IndexServiceOptions _options;
    readonly NameFilter _filter;
    readonly Action<string> _log;
    readonly ManualResetEvent _stop = new(false);
    readonly CancellationTokenSource _cancel = new();
    readonly List<Worker> _workers = [];
    bool _started, _disposed;

    public IndexService(Catalog catalog, IEnumerable<RootConfig> roots, NameFilter filter,
        IndexServiceOptions? options = null, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(filter);
        _catalog = catalog;
        _filter = filter;
        _options = options ?? new IndexServiceOptions();
        _log = log ?? (_ => { });
        foreach (var root in roots) _workers.Add(new Worker { RootId = root.Id, Path = root.Path });
    }

    /// <summary>Starts the background threads. Each root is scanned at once.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;
        _started = true;
        foreach (var worker in _workers)
        {
            worker.Thread = new Thread(() => Run(worker))
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "FolderLeap scan " + worker.RootId,
            };
            worker.Thread.Start();
        }
    }

    /// <summary>Scans now: one root, or all of them when <paramref name="rootId"/> is null.</summary>
    public void RefreshNow(string? rootId = null)
    {
        if (_disposed) return;
        foreach (var worker in _workers)
            if (rootId is null || worker.RootId == rootId) worker.Refresh.Set();
    }

    void Run(Worker worker)
    {
        var token = _cancel.Token;
        WaitHandle[] handles = [_stop, worker.Refresh, worker.Dirty];
        while (!token.IsCancellationRequested)
        {
            EnsureWatcher(worker);
            worker.Dirty.Reset();           // whatever was reported so far is covered by the scan that starts now
            var duration = TimeSpan.Zero;
            try
            {
                long started = Environment.TickCount64;
                _catalog.Scan(worker.RootId, token);
                duration = TimeSpan.FromMilliseconds(Environment.TickCount64 - started);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                // A scan must never take the program down. No message: it could contain a path.
                _log($"root {worker.RootId}: scan failed, {e.GetType().Name}");
            }

            long scanEnd = Environment.TickCount64;
            var interval = TimeSpan.FromTicks(Math.Max(_options.MinScanInterval.Ticks, duration.Ticks * _options.IntervalFactor));
            int signal = WaitHandle.WaitAny(handles, interval);
            if (signal == 0) return;
            if (signal != 2) continue;      // timeout or explicit refresh: scan now

            // Notifications: let them settle, and do not scan again too soon after the last scan.
            var gap = TimeSpan.FromTicks(Math.Max(_options.WatcherMinGap.Ticks, duration.Ticks * 2));
            long earliest = scanEnd + (long)gap.TotalMilliseconds;
            long wait = Math.Max((long)_options.WatcherDebounce.TotalMilliseconds, earliest - Environment.TickCount64);
            if (WaitHandle.WaitAny([_stop, worker.Refresh], TimeSpan.FromMilliseconds(wait)) == 0) return;
        }
    }

    void EnsureWatcher(Worker worker)
    {
        if (!_options.UseWatchers || worker.Watcher is not null) return;
        try
        {
            if (!Directory.Exists(worker.Path)) return;
            var watcher = new FileSystemWatcher(worker.Path)
            {
                IncludeSubdirectories = true,
                // Only names matter: content and timestamp changes are not reported at all.
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => OnChange(worker, e.Name);
            watcher.Deleted += (_, e) => OnChange(worker, e.Name);
            watcher.Renamed += (_, e) => { OnChange(worker, e.OldName); OnChange(worker, e.Name); };
            watcher.Error += (_, _) => OnWatcherError(worker, watcher);
            watcher.EnableRaisingEvents = true;
            worker.Watcher = watcher;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException
                                      or PlatformNotSupportedException or InvalidOperationException)
        {
            _log($"root {worker.RootId}: no change notifications, {e.GetType().Name}");
        }
    }

    void OnChange(Worker worker, string? relativePath)
    {
        if (_disposed) return;
        if (relativePath is not null && _filter.IsExcluded(Path.GetFileName(relativePath.AsSpan()))) return;
        worker.Dirty.Set();
    }

    void OnWatcherError(Worker worker, FileSystemWatcher watcher)
    {
        // Buffer overflow or the root went away: events were lost. Scan, and build a new watcher next time.
        if (_disposed) return;
        if (ReferenceEquals(Interlocked.CompareExchange(ref worker.Watcher, null, watcher), watcher))
        {
            // Not from inside its own callback.
            ThreadPool.QueueUserWorkItem(static w => { try { w.Dispose(); } catch (Exception) { } }, watcher, false);
        }
        worker.Dirty.Set();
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
        foreach (var worker in _workers) worker.Thread?.Join(TimeSpan.FromSeconds(5));
        _cancel.Dispose();
    }
}
