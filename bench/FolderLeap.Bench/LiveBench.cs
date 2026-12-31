using System.Diagnostics;
using FolderLeap.Core;

/// <summary>
/// What the program costs while it runs, on one made-up archive: loading the saved index, memory of the
/// whole process, one update of a folder, a complete scan, and the steady state of a busy disk with the
/// search window closed and open. It uses the same classes as the program (Catalog, IndexService) with a
/// disk that exists only in memory, so the numbers are the work of the program and not of a real disk.
///
///   dotnet run -c Release --project bench/FolderLeap.Bench -- live 1000x30 [seconds closed] [seconds open] [noscan]
///
/// The same file compiles against version 0.1.1 with the symbol BEFORE defined, to measure it the same way.
/// </summary>
static class LiveBench
{
    /// <summary>Answers for the folders it was told about, and for every other folder from a list of the whole archive.</summary>
    sealed class Disk(string rootPath) : IDirectoryLister
#if !BEFORE
        , IVolumeInfo
#endif
    {
        /// <summary>A pause of one millisecond every this many folders read, to make a complete scan last as on a real disk; 0: none.</summary>
        public int PauseEvery;
#if !BEFORE
        public VolumeFacts? Describe(string path) => new("Fixed", "NTFS");
#endif

        readonly Dictionary<string, List<DirectoryItem>> _folders = new(StringComparer.Ordinal);
        public RootSnapshot? Everything;
        public long Listed;

        public void Set(string path, List<DirectoryItem> items)
        {
            lock (_folders) _folders[path] = items;
        }

        public List<DirectoryItem> Get(string path)
        {
            lock (_folders) return _folders[path];
        }

        public bool DirectoryExists(string path) => true;

        public IEnumerable<DirectoryItem> List(string path)
        {
            long n = Interlocked.Increment(ref Listed);
            if (PauseEvery > 0 && n % PauseEvery == 0) Thread.Sleep(1);
            lock (_folders)
                if (_folders.TryGetValue(path, out var items)) return items.ToArray();
            if (Everything is null) throw new DirectoryNotFoundException();
            var names = path.Length <= rootPath.Length ? [] : path[(rootPath.Length + 1)..].Split(Path.DirectorySeparatorChar);
            int id = Everything.Find(names);
            if (id == -2) throw new DirectoryNotFoundException();
            var result = new List<DirectoryItem>();
            foreach (int child in Everything.Children(id)) result.Add(new DirectoryItem(Everything.GetName(child), Everything.IsDirectory(child), false));
            return result;
        }
    }

    static string PathOf(RootSnapshot snapshot, string rootPath, int id)
    {
        var parts = new Stack<string>();
        for (; id >= 0; id = snapshot.GetParent(id)) parts.Push(snapshot.GetName(id));
        return parts.Count == 0 ? rootPath : Path.Join(rootPath, string.Join(Path.DirectorySeparatorChar, parts));
    }

    static List<DirectoryItem> Items(RootSnapshot snapshot, int folder)
    {
        var items = new List<DirectoryItem>();
        foreach (int child in snapshot.Children(folder)) items.Add(new DirectoryItem(snapshot.GetName(child), snapshot.IsDirectory(child), false));
        return items;
    }

    static double Mb(long bytes) => bytes / 1048576.0;

    static (double Ms, double AllocatedMb) Measure(Action action)
    {
        long allocated = GC.GetTotalAllocatedBytes(true);
        long started = Stopwatch.GetTimestamp();
        action();
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return (ms, Mb(GC.GetTotalAllocatedBytes(true) - allocated));
    }

    static int Search(Catalog catalog, string query) =>
#if BEFORE
        catalog.Current.Index.Search(query, 50).Count;
#else
        catalog.Current.Search(query, 50).Count;
#endif

    static void SearchTimes(Catalog catalog, string title, string[] queries)
    {
        foreach (var query in queries)
            for (int i = 0; i < 60; i++) Search(catalog, query);
        Thread.Sleep(200);
        Console.WriteLine($"  search, {title}:");
        foreach (var query in queries)
        {
            var times = new double[100];
            int hits = 0;
            for (int i = 0; i < times.Length; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                hits = Search(catalog, query);
                times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }
            Array.Sort(times);
            Console.WriteLine($"    {query,-30} median {times[50],7:F2} ms   hits {hits}");
        }
    }

    /// <summary>
    /// The memory of a process that does nothing but hold the archive, as the program does when it has
    /// just started: run in a process of its own on a folder prepared with "prepare", so that nothing of
    /// the benchmark itself is counted.
    /// </summary>
    public static void Memory(string data, string rootPath)
    {
        using var process = Process.GetCurrentProcess();
        long before = process.WorkingSet64;
        var root = new RootConfig { Id = "bench", Label = "Archivio", Path = rootPath };
        var catalog = new Catalog([root], data, new NameFilter(AppConfig.DefaultExcludeNames));
        var load = Stopwatch.StartNew();
        catalog.LoadSaved();
        double loadMs = load.Elapsed.TotalMilliseconds;
        int entries = catalog.GetStatus("bench").EntryCount;
        Search(catalog, "rosa contratti");
        void Report(string when)
        {
            process.Refresh();
            Console.WriteLine($"  {when}: working set {Mb(process.WorkingSet64):F0} MB, private {Mb(process.PrivateMemorySize64):F0} MB, " +
                              $"data {Mb(GC.GetTotalMemory(false)):F0} MB = {(double)process.WorkingSet64 / entries:F0} bytes of working set per entry");
        }
#if BEFORE
        Console.WriteLine($"\n== 0.1.1, a process with the archive alone: {entries:N0} entries, empty process {Mb(before):F0} MB, loaded in {loadMs:F0} ms");
#else
        Console.WriteLine($"\n== this version, a process with the archive alone: {entries:N0} entries, empty process {Mb(before):F0} MB, loaded in {loadMs:F0} ms");
#endif
        Report("right after loading");
        Thread.Sleep(3000);
        Report("3 s later");
        long t0 = Stopwatch.GetTimestamp();
#if BEFORE
        catalog.Current.Index.SearchWithCorrection("garibladi fatutre", 50);
#else
        catalog.Current.SearchWithCorrection("garibladi fatutre", 50);
#endif
        Console.WriteLine($"  first search with a typo: {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms");
        for (int i = 0; i < 200; i++) Search(catalog, "rosa fatture 2024");
        Thread.Sleep(30000);
        Report("30 s later, after 200 searches");
        GC.KeepAlive(catalog);
    }

    public static void Run(List<string> names, List<int> parents, List<bool> isDir, string[] queries, int secondsClosed, int secondsOpen, bool withScan, string? prepare = null,
        int secondsWithScans = 0)
    {
#if BEFORE
        const string version = "0.1.1";
#else
        const string version = "this version";
#endif
        string data = Path.Combine(Path.GetTempPath(), "folderleap-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        string rootPath = OperatingSystem.IsWindows() ? @"B:\bench" : "/bench";
        if (secondsWithScans > 0)
        {
            // A real, empty folder: notifications can be asked for it, as on a real disk. What is in the archive stays made up.
            // Not inside the data folder: the program ignores what happens there.
            rootPath = data + "-disk";
            Directory.CreateDirectory(rootPath);
        }
        try
        {
            // The archive on disk, as the program saved it. The first entry is the made-up root: it becomes the archive folder.
            // The made-up data may repeat a name inside a folder, which a real folder cannot do: such names get a number.
            var taken = new HashSet<(int, string)>();
            for (int i = 1; i < names.Count; i++)
                for (int n = 2; !taken.Add((parents[i], names[i])); n++) names[i] = $"{names[i]} ({n})";
            taken = null;
            var snapshot = new RootSnapshot(rootPath, DateTime.UtcNow, names.Skip(1).ToArray(), parents.Skip(1).Select(p => p - 1).ToArray(), isDir.Skip(1).ToArray());
            // In the order of a scan, as the program writes it.
            snapshot = FolderTree.FromSnapshot(snapshot).ToSnapshot(rootPath, DateTime.UtcNow, out _);
            int entries = snapshot.Count;
            names.Clear(); parents.Clear(); isDir.Clear();
            names.TrimExcess(); parents.TrimExcess(); isDir.TrimExcess();
            var root = new RootConfig { Id = "bench", Label = "Archivio", Path = rootPath };
            SnapshotFile.Save(Path.Combine(data, "index-bench.bin"), snapshot);
            long fileSize = new FileInfo(Path.Combine(data, "index-bench.bin")).Length;
            if (prepare is not null)
            {
                Directory.CreateDirectory(prepare);
                File.Copy(Path.Combine(data, "index-bench.bin"), Path.Combine(prepare, "index-bench.bin"), overwrite: true);
                var prepared = new ScanStateFile();
                prepared.Roots["bench"] = new ScanStateFile.Entry
                {
                    Path = rootPath, LastFullUtc = DateTime.UtcNow, Seconds = 30,
#if !BEFORE
                    Exclusions = new NameFilter(AppConfig.DefaultExcludeNames).Signature,
#endif
                };
                prepared.Save(Path.Combine(prepare, "scan-state.json"));
                Console.WriteLine($"prepared {entries:N0} entries in {prepare} for root {rootPath}");
                return;
            }

            // Folders used later, chosen now so that the big list can be let go before memory is measured.
            var random = new Random(5);
            var leafFolders = new List<int>();
            var topFolders = new List<int>();
            for (int i = 0; i < entries; i++)
            {
                if (!snapshot.IsDirectory(i)) continue;
                if (snapshot.GetParent(i) < 0) topFolders.Add(i);
                else if (snapshot.Children(i).Any(c => !snapshot.IsDirectory(c))) leafFolders.Add(i);
            }
            var disk = new Disk(rootPath);
            var hot = Enumerable.Range(0, 400).Select(_ => leafFolders[random.Next(leafFolders.Count)]).Distinct().Take(300).ToList();
            var hotPaths = hot.Select(f => PathOf(snapshot, rootPath, f)).ToList();
            for (int h = 0; h < hot.Count; h++) disk.Set(hotPaths[h], Items(snapshot, hot[h]));
            int big = topFolders[topFolders.Count / 2];
            string bigPath = PathOf(snapshot, rootPath, big);
            var keep = withScan ? snapshot : null;
            // What a moved folder contains, for the folder that will take its place.
            var moved = new List<(string Relative, List<DirectoryItem> Items)>();
            var pending = new Stack<(int Id, string Relative)>();
            pending.Push((big, ""));
            int movedEntries = 0;
            while (pending.TryPop(out var next))
            {
                var items = Items(snapshot, next.Id);
                moved.Add((next.Relative, items));
                movedEntries += items.Count;
                foreach (int child in snapshot.Children(next.Id))
                    if (snapshot.IsDirectory(child)) pending.Push((child, Path.Join(next.Relative, snapshot.GetName(child))));
            }
            var rootItems = Items(snapshot, -1);
            string bigName = snapshot.GetName(big);
            // A large move: a tenth of the archive gets another path at once, as when a folder near the top is renamed.
            var manyNames = new List<string>();
            var manyMoved = new List<(string Relative, List<DirectoryItem> Items)>();
            int manyEntries = 0;
            if (withScan)
            {
                foreach (int top in topFolders.Where(t => t != big).Take(topFolders.Count / 10))
                {
                    manyNames.Add(snapshot.GetName(top));
                    pending.Push((top, snapshot.GetName(top) + " (spostato)"));
                    manyEntries++;
                    while (pending.TryPop(out var next))
                    {
                        var items = Items(snapshot, next.Id);
                        manyMoved.Add((next.Relative, items));
                        manyEntries += items.Count;
                        foreach (int child in snapshot.Children(next.Id))
                            if (snapshot.IsDirectory(child)) pending.Push((child, Path.Join(next.Relative, snapshot.GetName(child))));
                    }
                }
            }
            snapshot = null!;

            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            long managedBefore = GC.GetTotalMemory(true), workingBefore = process.WorkingSet64;

            var options = new CatalogOptions();
            var filter = new NameFilter(AppConfig.DefaultExcludeNames);
            // As after a complete scan of this version: the saved index is known to follow the exclusions in use.
            var state = new ScanStateFile();
            state.Roots["bench"] = new ScanStateFile.Entry
            {
                Path = rootPath, LastFullUtc = DateTime.UtcNow, Seconds = 30,
#if !BEFORE
                Exclusions = filter.Signature,
#endif
            };
            state.Save(Path.Combine(data, "scan-state.json"));
            var catalog = new Catalog([root], data, filter, disk, null, null, options);
            var load = Measure(catalog.LoadSaved);
            Search(catalog, "rosa contratti");
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Thread.Sleep(500);
            process.Refresh();
            long managed = GC.GetTotalMemory(true) - managedBefore, working = process.WorkingSet64 - workingBefore;
            Console.WriteLine($"\n== {version}: {entries:N0} entries, index file {Mb(fileSize):F0} MB");
            Console.WriteLine($"  start from the saved index: {load.Ms:F0} ms, {load.AllocatedMb:F0} MB allocated on the way");
            Console.WriteLine($"  memory kept for the archive: {Mb(managed):F1} MB of data = {(double)managed / entries:F0} bytes per entry; " +
                              $"working set of the process grew by {Mb(working):F0} MB (whole process now {Mb(process.WorkingSet64):F0} MB)");

            SearchTimes(catalog, "index as loaded", queries);
#if BEFORE
            var typo = Measure(() => catalog.Current.Index.SearchWithCorrection("garibladi fatutre", 50));
#else
            var typo = Measure(() => catalog.Current.SearchWithCorrection("garibladi fatutre", 50));
#endif
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Console.WriteLine($"  first search with a typo (builds the list of known words): {typo.Ms:F0} ms; data kept afterwards {Mb(GC.GetTotalMemory(true) - managedBefore):F1} MB");

            // One new file in one folder, thirty times in thirty folders.
            var times = new List<double>();
            var allocations = new List<double>();
            for (int i = 0; i < 30; i++)
            {
                var items = new List<DirectoryItem>(disk.Get(hotPaths[i])) { new($"appena arrivato {i}.pdf", false, false) };
                disk.Set(hotPaths[i], items);
                UpdateOutcome outcome = default;
                var one = Measure(() => outcome = catalog.UpdateFolders("bench", [hotPaths[i]]));
                if (outcome != UpdateOutcome.Updated) throw new InvalidOperationException($"Update {outcome}.");
                times.Add(one.Ms);
                allocations.Add(one.AllocatedMb);
            }
            times.Sort();
            allocations.Sort();
            if (Search(catalog, "appena arrivato") != 30) throw new InvalidOperationException("The new files are not found.");
            Console.WriteLine($"  one new file in one folder: median {times[15]:F2} ms, {allocations[15] * 1024:F0} KB allocated (thirty folders, one at a time)");

            // A thousand new files in one folder.
            {
                var items = new List<DirectoryItem>(disk.Get(hotPaths[40]));
                for (int i = 0; i < 1000; i++) items.Add(new DirectoryItem($"scaricato {i:0000}.pdf", false, false));
                disk.Set(hotPaths[40], items);
                var many = Measure(() => catalog.UpdateFolders("bench", [hotPaths[40]]));
                Console.WriteLine($"  1,000 new files in one folder: {many.Ms:F1} ms, {many.AllocatedMb:F2} MB allocated");
            }

            // A folder with everything below it gets another name: all it contains has a new path.
            {
                string newName = bigName + " (rinominato)";
                disk.Set(rootPath, rootItems.Select(i => i.Name == bigName ? i with { Name = newName } : i).ToList());
                foreach (var (relative, items) in moved) disk.Set(Path.Join(rootPath, newName, relative), items);
                UpdateOutcome outcome = default;
                var rename = Measure(() => outcome = catalog.UpdateFolders("bench", [rootPath]));
                Console.WriteLine($"  a folder with {movedEntries:N0} entries below it is renamed: {rename.Ms:F1} ms, {rename.AllocatedMb:F2} MB allocated ({outcome}, {moved.Count:N0} folders read)");
            }
            var status = catalog.GetStatus("bench");
#if !BEFORE
            Console.WriteLine($"  small part of the index now: {status.PendingChanges:N0} entries in {status.ChangedFolders:N0} folders, parts put together {status.Merges} times");
#endif
            SearchTimes(catalog, "after these updates", queries);
            var save = Measure(() => catalog.Flush());
            Console.WriteLine($"  saving what changed: {save.Ms:F0} ms, files now: " +
                              string.Join(", ", Directory.GetFiles(data).Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length / 1024.0:N0} KB")));

            if (manyNames.Count > 0)
            {
                var gone = manyNames.ToHashSet(StringComparer.Ordinal);
                disk.Set(rootPath, disk.Get(rootPath).Select(i => gone.Contains(i.Name) ? i with { Name = i.Name + " (spostato)" } : i).ToList());
                foreach (var (relative, items) in manyMoved) disk.Set(Path.Join(rootPath, relative), items);
                UpdateOutcome outcome = default;
                var move = Measure(() => outcome = catalog.UpdateFolders("bench", [rootPath]));
                status = catalog.GetStatus("bench");
                Console.WriteLine($"  {manyNames.Count} folders with {manyEntries:N0} entries in all get another path at once: {move.Ms:F0} ms, {move.AllocatedMb:F0} MB allocated ({outcome}, {manyMoved.Count:N0} folders read" +
#if !BEFORE
                                  $", parts put together {status.Merges} times, small part now {status.PendingChanges:N0} entries" +
#endif
                                  ")");
                if (Search(catalog, "spostato") == 0) throw new InvalidOperationException("The moved folders are not found.");
                manyMoved.Clear();
            }

            if (keep is not null)
            {
                // The complete scan reads every folder from the list of the whole archive; the folders changed above answer for themselves.
                disk.Everything = keep;
                ScanOutcome outcome = default;
                long cpu = Process.GetCurrentProcess().TotalProcessorTime.Ticks;
                var scan = Measure(() => outcome = catalog.Scan("bench"));
                double cpuSeconds = TimeSpan.FromTicks(Process.GetCurrentProcess().TotalProcessorTime.Ticks - cpu).TotalSeconds;
                Console.WriteLine($"  one complete scan (disk in memory): {scan.Ms:F0} ms, {cpuSeconds:F2} s of processor, {scan.AllocatedMb:F0} MB allocated ({outcome})");
            }

            if (secondsWithScans > 0) SteadyWithScans(catalog, root, disk, hotPaths, secondsWithScans, leafFolders.Count + topFolders.Count);
            else if (secondsOpen > 0) Steady(catalog, root, disk, hotPaths, secondsClosed, secondsOpen);
            GC.KeepAlive(catalog);
        }
        finally
        {
            try { Directory.Delete(data, recursive: true); } catch (IOException) { }
            try { if (Directory.Exists(data + "-disk")) Directory.Delete(data + "-disk", recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// As <see cref="Steady"/>, with the search window closed and complete scans at the times the program
    /// chooses. A complete scan is made to last about 32 seconds, as measured on a real system disk of
    /// 680,000 entries: the schedule depends on that duration. The time is spent waiting, as on a disk.
    /// </summary>
    static void SteadyWithScans(Catalog catalog, RootConfig root, Disk disk, List<string> hotPaths, int seconds, int folders)
    {
        int scans = 0;
        void Log(string line)
        {
            if (line.Contains("check started", StringComparison.Ordinal)) Interlocked.Increment(ref scans);
        }
        // The catalog was made without a log: count scans from the status instead.
        disk.PauseEvery = Math.Max(1, folders / 29000);
        var one = Stopwatch.StartNew();
        using (var before = Process.GetCurrentProcess())
        {
            var cpu0 = before.TotalProcessorTime;
            long allocated0 = GC.GetTotalAllocatedBytes(true);
            var outcome = catalog.Scan("bench");
            before.Refresh();
            Console.WriteLine($"  one complete scan made to last as on a real disk: {one.Elapsed.TotalSeconds:F0} s, {(before.TotalProcessorTime - cpu0).TotalSeconds:F2} s of processor, " +
                              $"{Mb(GC.GetTotalAllocatedBytes(true) - allocated0):F0} MB allocated ({outcome})");
        }
        var options = new IndexServiceOptions();        // everything as in the program
        using var service = new IndexService(catalog, [root], new NameFilter(AppConfig.DefaultExcludeNames), options, Log, null, atProgramStart: false);
        service.Start();
        using var stop = new CancellationTokenSource();
        var generator = new Thread(() =>
        {
            var random = new Random(9);
            long n = 0;
            while (!stop.IsCancellationRequested)
            {
                string folder = hotPaths[random.Next(hotPaths.Count)];
                var items = new List<DirectoryItem>(disk.Get(folder));
                string name = $"temporaneo {n++}.dat";
                int at = items.FindIndex(i => i.Name.StartsWith("temporaneo ", StringComparison.Ordinal));
                if (at >= 0) items[at] = new DirectoryItem(name, false, false);
                else items.Add(new DirectoryItem(name, false, false));
                disk.Set(folder, items);
                service.ReportChange("bench", Path.Join(folder, name));
                Thread.Sleep(50);
            }
        })
        { IsBackground = true };
        generator.Start();
        Thread.Sleep(3000);
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        long allocated = GC.GetTotalAllocatedBytes(true);
        var first = service.GetStatuses()[0];
        DateTime started = DateTime.UtcNow;
        int completed = 0;
        DateTime? lastIndexTime = first.IndexTimeUtc;
        while ((DateTime.UtcNow - started).TotalSeconds < seconds)
        {
            Thread.Sleep(1000);
            var now = service.GetStatuses()[0];
            if (now.IndexTimeUtc != lastIndexTime) { completed++; lastIndexTime = now.IndexTimeUtc; }
        }
        process.Refresh();
        var last = service.GetStatuses()[0];
        double hours = seconds / 3600.0;
        double cpuSeconds = (process.TotalProcessorTime - cpu).TotalSeconds;
        Console.WriteLine($"  steady state with complete scans, search window closed, {seconds} s measured: processor {cpuSeconds / seconds * 100:F2}% of one core " +
                          $"({cpuSeconds / hours:F0} s per hour), allocated {Mb(GC.GetTotalAllocatedBytes(true) - allocated) / hours / 1024:F2} GB per hour, " +
                          $"{completed} complete scans ended ({completed / hours:F1} per hour), {(last.FolderUpdates - first.FolderUpdates) / hours:F0} updates per hour, " +
                          $"next complete scan in {(last.NextCheckUtc is DateTime next ? (next - DateTime.UtcNow).TotalMinutes : double.NaN):F0} min"
#if !BEFORE
                          + $", notifications relied on: {last.NotificationsTrusted} ({last.TrustReason})"
#endif
                          );
        stop.Cancel();
        generator.Join();
    }

    /// <summary>
    /// A busy system disk: twenty times a second a file is renamed in one of three hundred folders, all day.
    /// No complete scans, to see the cost of following the changes alone.
    /// </summary>
    static void Steady(Catalog catalog, RootConfig root, Disk disk, List<string> hotPaths, int secondsClosed, int secondsOpen)
    {
        var options = new IndexServiceOptions { UseWatchers = false, MinScanInterval = TimeSpan.FromHours(12) };
        using var service = new IndexService(catalog, [root], new NameFilter(AppConfig.DefaultExcludeNames), options, null, null, atProgramStart: false);
        service.Start();
        using var stop = new CancellationTokenSource();
        var generator = new Thread(() =>
        {
            var random = new Random(9);
            long n = 0;
            while (!stop.IsCancellationRequested)
            {
                string folder = hotPaths[random.Next(hotPaths.Count)];
                var items = new List<DirectoryItem>(disk.Get(folder));
                string name = $"temporaneo {n++}.dat";
                int at = items.FindIndex(i => i.Name.StartsWith("temporaneo ", StringComparison.Ordinal));
                if (at >= 0) items[at] = new DirectoryItem(name, false, false);
                else items.Add(new DirectoryItem(name, false, false));
                disk.Set(folder, items);
                service.ReportChange("bench", Path.Join(folder, name));
                Thread.Sleep(50);
            }
        })
        { IsBackground = true };
        generator.Start();

        void Phase(string title, int seconds)
        {
            if (seconds <= 0) return;
            GC.Collect();
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            long allocated = GC.GetTotalAllocatedBytes(true);
            long listed = Interlocked.Read(ref disk.Listed);
            var before = service.GetStatuses()[0];
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            process.Refresh();
            var after = service.GetStatuses()[0];
            double hours = seconds / 3600.0;
            double cpuSeconds = (process.TotalProcessorTime - cpu).TotalSeconds;
            Console.WriteLine($"  steady state, {title}, {seconds} s measured: processor {cpuSeconds / seconds * 100:F2}% of one core " +
                              $"({cpuSeconds / hours:F0} s per hour), allocated {Mb(GC.GetTotalAllocatedBytes(true) - allocated) / hours / 1024:F2} GB per hour, " +
                              $"{(after.FolderUpdates - before.FolderUpdates) / hours:F0} updates and {(Interlocked.Read(ref disk.Listed) - listed) / hours:F0} folder readings per hour"
#if !BEFORE
                              + $", parts put together {after.Merges - before.Merges} times, small part {after.PendingChanges:N0} entries"
#endif
                              );
        }
#if BEFORE
        Phase("(0.1.1 makes no difference between window closed and open)", secondsOpen);
#else
        Phase("search window closed", secondsClosed);
        service.SetAttention(true);
        Phase("search window open", secondsOpen);
#endif
        stop.Cancel();
        generator.Join();
    }
}
