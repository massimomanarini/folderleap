namespace FolderLeap.Core.Tests;

public static class CatalogTests
{
    /// <summary>Two archives, "Clienti" and "Progetti", in two temp folders, plus a data folder.</summary>
    sealed class World : IDisposable
    {
        public readonly TempFolder Temp = new();
        public readonly RootConfig Clienti, Progetti;
        public readonly FaultyLister Lister = new(FileSystemLister.Instance);
        public readonly List<string> Log = [];

        public World()
        {
            Temp.Make(
                "clienti/Rossi/Contratti/Contratto fornitura.pdf", "clienti/Rossi/Fatture/2024/Nota credito.pdf",
                "clienti/Bianchi/Contratti/", "progetti/Rossi/Contratti/", "progetti/Verdi/piano.pdf", "data/");
            Clienti = new RootConfig { Id = "clienti", Label = "Clienti", Path = Temp.PathOf("clienti") };
            Progetti = new RootConfig { Id = "progetti", Label = "Progetti", Path = Temp.PathOf("progetti") };
        }

        public string Data => Temp.PathOf("data");

        public Catalog NewCatalog() =>
            new([Clienti, Progetti], Data, new NameFilter(AppConfig.DefaultExcludeNames), Lister, log: m => { lock (Log) Log.Add(m); });

        public void Dispose() => Temp.Dispose();
    }

    static List<string> Search(Catalog catalog, string query)
    {
        var view = catalog.Current;
        return view.Search(query, 50).Select(h => view.DisplayPathOf(h.Id, "/", includeRootLabel: true)).ToList();
    }

    static RootStatus Status(Catalog catalog, string id) => catalog.GetStatuses().Single(s => s.Id == id);

    /// <summary>Scans completed so far, counted from the log.</summary>
    static int ScanCount(World world)
    {
        lock (world.Log) return world.Log.Count(m => m.Contains(": scan ", StringComparison.Ordinal));
    }

    static void WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new CheckException($"timed out waiting for: {what}");
            Thread.Sleep(20);
        }
    }

    public static void Register(TestRunner runner)
    {
        runner.Group("Catalog: several roots, saved index, refresh");

        runner.Test("roots are searched together and results map to real paths", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            Check.Sequence(["Clienti"], Search(catalog, "clienti"), "labels are searchable before any scan");
            Check.Equal(RootState.NotScannedYet, Status(catalog, "clienti").State);

            Check.Equal(ScanOutcome.Updated, catalog.Scan("clienti"));
            Check.Equal(ScanOutcome.Updated, catalog.Scan("progetti"));
            Check.Sequence(
                ["Clienti/Rossi/Contratti", "Progetti/Rossi/Contratti"], Search(catalog, "rossi contratti"),
                "first configured root first");
            Check.Sequence(["Progetti/Rossi/Contratti"], Search(catalog, "progetti rossi contratti"));

            var view = catalog.Current;
            var hit = view.Search("nota credito", 5)[0];
            string full = view.FullPathOf(hit.Id);
            Check.Equal(world.Temp.PathOf("clienti/Rossi/Fatture/2024/Nota credito.pdf"), full);
            Check.True(File.Exists(full), "the path exists on disk");
            Check.Equal("clienti", view.RootOf(hit.Id).Id);
            Check.Equal("Rossi > Fatture > 2024 > Nota credito.pdf", view.DisplayPathOf(hit.Id, " > ", includeRootLabel: false));

            int progetti = view.Search("progetti", 5)[0].Id;
            Check.True(view.IsRoot(progetti), "root entry");
            Check.Equal(world.Progetti.Path, view.FullPathOf(progetti));
            Check.Equal("Progetti", view.DisplayPathOf(progetti, " > ", includeRootLabel: false), "a root shows its label anyway");
            Check.Equal(view.EntryCount, 2 + Status(catalog, "clienti").EntryCount + Status(catalog, "progetti").EntryCount, "every entry and the two roots");
            Check.Equal(2, view.RootCount);

            var status = Status(catalog, "clienti");
            Check.Equal(RootState.UpToDate, status.State);
            Check.Equal(8, status.EntryCount);
            Check.True(status.IndexTimeUtc is not null && status.LastScanDuration is not null, "times are reported");
        });

        runner.Test("rows for the search window", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            catalog.Scan("progetti");

            var list = ResultBuilder.Search(catalog.Current, "rossi fatutre", 50);
            Check.Equal("rossi fatture", list.CorrectedQuery);
            var row = list.Items[0];
            Check.Equal("Fatture", row.Name);
            Check.True(row.IsDirectory, "folder");
            Check.Equal(world.Temp.PathOf("clienti/Rossi/Fatture"), row.FullPath);
            Check.Sequence(["Clienti", "Rossi", "Fatture"], row.DisplayParts, "with two roots the label is shown");

            var content = ResultBuilder.FolderContent(catalog.Scanner, row.FullPath);
            Check.Sequence(["2024"], content.Select(i => i.Name));
            Check.Equal(world.Temp.PathOf("clienti/Rossi/Fatture/2024"), content[0].FullPath);
            Check.True(content[0].IsDirectory, "folder");

            var single = new Catalog([world.Clienti], world.Data, NameFilter.None);
            single.Scan("clienti");
            Check.Sequence(["Rossi", "Fatture"], ResultBuilder.Search(single.Current, "rossi fatture", 5).Items[0].DisplayParts,
                "with one root the label is not shown");
            Check.Equal(0, ResultBuilder.Search(single.Current, "", 5).Items.Count);
        });

        runner.Test("an unreachable root keeps its index while the others keep updating", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            catalog.Scan("progetti");
            var indexTime = Status(catalog, "progetti").IndexTimeUtc;

            Directory.Move(world.Progetti.Path, world.Temp.PathOf("unplugged"));
            world.Temp.Make("clienti/Neri/Contratti/");
            Check.Equal(ScanOutcome.RootUnavailable, catalog.Scan("progetti"));
            Check.Equal(ScanOutcome.Updated, catalog.Scan("clienti"));

            Check.Sequence(["Progetti/Verdi/piano.pdf"], Search(catalog, "verdi piano"), "the offline root is still searchable");
            Check.Sequence(["Clienti/Neri/Contratti"], Search(catalog, "neri contratti"), "the other root was updated");
            Check.Equal(RootState.Unavailable, Status(catalog, "progetti").State);
            Check.Equal(indexTime, Status(catalog, "progetti").IndexTimeUtc, "the age of the kept index is known");
            Check.Equal(4, Status(catalog, "progetti").EntryCount);
            Check.True(SnapshotFile.TryLoad(catalog.IndexFilePath("progetti"), world.Progetti.Path) is { Count: 4 }, "saved index untouched");

            Directory.Move(world.Temp.PathOf("unplugged"), world.Progetti.Path);
            Check.Equal(ScanOutcome.Unchanged, catalog.Scan("progetti"), "back online, nothing changed");
            Check.Equal(RootState.UpToDate, Status(catalog, "progetti").State);
        });

        runner.Test("a root that was never reachable does not block the others", () =>
        {
            using var world = new World();
            Directory.Delete(world.Progetti.Path, recursive: true);
            var catalog = world.NewCatalog();
            Check.Equal(ScanOutcome.RootUnavailable, catalog.Scan("progetti"));
            Check.Equal(ScanOutcome.Updated, catalog.Scan("clienti"));
            Check.Sequence(["Clienti/Rossi/Contratti"], Search(catalog, "rossi contratti"));
            Check.Equal(0, Status(catalog, "progetti").EntryCount);
            Check.True(!File.Exists(catalog.IndexFilePath("progetti")), "no index file for a root never read");
        });

        runner.Test("over 30% fewer entries: the index stays until a second scan agrees", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            var before = catalog.Current;
            byte[] savedBefore = File.ReadAllBytes(catalog.IndexFilePath("clienti"));

            Directory.Delete(world.Temp.PathOf("clienti/Rossi"), recursive: true);     // 6 of 8 entries
            Check.Equal(ScanOutcome.KeptPreviousDropNotConfirmed, catalog.Scan("clienti"));
            Check.True(ReferenceEquals(before, catalog.Current), "the index in use did not change");
            Check.Sequence(["Clienti/Rossi/Contratti"], Search(catalog, "rossi contratti"));
            Check.Equal(RootState.DropNotConfirmed, Status(catalog, "clienti").State);
            Check.Sequence(savedBefore, File.ReadAllBytes(catalog.IndexFilePath("clienti")), "the saved index did not change");

            Check.Equal(ScanOutcome.Updated, catalog.Scan("clienti"), "second scan agrees: the drop is real");
            Check.Equal(0, Search(catalog, "rossi").Count);
            Check.Equal(2, Status(catalog, "clienti").EntryCount);
            Check.Equal(RootState.UpToDate, Status(catalog, "clienti").State);
        });

        runner.Test("a drop that was a glitch never reaches the index", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            string rossi = world.Temp.PathOf("clienti/Rossi"), away = world.Temp.PathOf("away");
            Directory.Move(rossi, away);
            Check.Equal(ScanOutcome.KeptPreviousDropNotConfirmed, catalog.Scan("clienti"));
            Directory.Move(away, rossi);
            Check.Equal(ScanOutcome.Unchanged, catalog.Scan("clienti"));
            Check.Equal(RootState.UpToDate, Status(catalog, "clienti").State);
            Directory.Move(rossi, away);
            Check.Equal(ScanOutcome.KeptPreviousDropNotConfirmed, catalog.Scan("clienti"), "the earlier glitch does not count as confirmation");
        });

        runner.Test("a root found empty never wipes its index", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            Directory.Move(world.Clienti.Path, world.Temp.PathOf("away"));
            Directory.CreateDirectory(world.Clienti.Path);          // mounted, but nothing inside
            for (int i = 0; i < 3; i++) Check.Equal(ScanOutcome.KeptPreviousEmpty, catalog.Scan("clienti"), $"scan {i + 1}");
            Check.Equal(RootState.EmptyNotAccepted, Status(catalog, "clienti").State);
            Check.Sequence(["Clienti/Rossi/Contratti"], Search(catalog, "rossi contratti"));
        });

        runner.Test("the saved index is searchable at startup, before any scan", () =>
        {
            using var world = new World();
            var first = world.NewCatalog();
            first.Scan("clienti");
            first.Scan("progetti");

            world.Lister.Failures[world.Clienti.Path] = () => new CheckException("LoadSaved must not touch the archives");
            world.Lister.Failures[world.Progetti.Path] = world.Lister.Failures[world.Clienti.Path];
            var second = world.NewCatalog();
            int changes = 0;
            second.Changed += () => changes++;
            second.LoadSaved();
            Check.Equal(1, changes, "one notification");
            Check.Sequence(["Clienti/Rossi/Contratti", "Progetti/Rossi/Contratti"], Search(second, "rossi contratti"));
            Check.Equal(RootState.UpToDate, Status(second, "clienti").State);
            Check.True(Status(second, "clienti").IndexTimeUtc is not null, "index time comes from the file");
        });

        runner.Test("a damaged index file is ignored and replaced by the next scan", () =>
        {
            using var world = new World();
            var first = world.NewCatalog();
            first.Scan("clienti");
            first.Scan("progetti");
            string file = first.IndexFilePath("clienti");
            byte[] bytes = File.ReadAllBytes(file);
            bytes[bytes.Length / 2] ^= 0xFF;
            File.WriteAllBytes(file, bytes);

            var second = world.NewCatalog();
            second.LoadSaved();
            Check.Equal(RootState.NotScannedYet, Status(second, "clienti").State, "damaged file ignored");
            Check.Sequence(["Progetti/Rossi/Contratti"], Search(second, "rossi contratti"), "the other root loads normally");
            Check.Equal(ScanOutcome.Updated, second.Scan("clienti"));
            Check.True(SnapshotFile.TryLoad(file, world.Clienti.Path) is { Count: 8 }, "the file is good again");
        });

        runner.Test("an index saved for another path is not used", () =>
        {
            using var world = new World();
            world.NewCatalog().Scan("clienti");
            world.Clienti.Path = world.Progetti.Path + "-moved";
            var catalog = world.NewCatalog();
            catalog.LoadSaved();
            Check.Equal(RootState.NotScannedYet, Status(catalog, "clienti").State);
        });

        runner.Test("an unchanged root keeps the same index and does not rewrite its file", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            var view = catalog.Current;
            var written = File.GetLastWriteTimeUtc(catalog.IndexFilePath("clienti"));
            var indexTime = Status(catalog, "clienti").IndexTimeUtc;
            Thread.Sleep(30);
            Check.Equal(ScanOutcome.Unchanged, catalog.Scan("clienti"));
            Check.True(ReferenceEquals(view, catalog.Current), "same view, so ids stay valid");
            Check.Equal(written, File.GetLastWriteTimeUtc(catalog.IndexFilePath("clienti")));
            Check.True(Status(catalog, "clienti").IndexTimeUtc > indexTime, "but the index is known to be current");
        });

        runner.Test("a branch that fails keeps its entries in the index", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            world.Lister.Failures[world.Temp.PathOf("clienti/Rossi/Fatture")] = () => new IOException("network error");
            world.Temp.Make("clienti/Bianchi/Contratti/nuovo.pdf");
            Check.Equal(ScanOutcome.Updated, catalog.Scan("clienti"));
            Check.Sequence(["Clienti/Rossi/Fatture/2024/Nota credito.pdf"], Search(catalog, "nota credito"), "old branch still there");
            Check.Sequence(["Clienti/Bianchi/Contratti/nuovo.pdf"], Search(catalog, "nuovo"), "the rest is current");
            Check.Equal(1, Status(catalog, "clienti").FailedDirectories);
            lock (world.Log)
            {
                Check.True(world.Log.Any(m => m.Contains("failed 1") && m.Contains("carried over 1")), "the log reports the failure");
                Check.True(!world.Log.Any(m => m.Contains("Rossi") || m.Contains("Fatture") || m.Contains(world.Temp.Root)),
                    "the log never contains names or paths");
            }
        });

        runner.Test("excluded names never reach the index", () =>
        {
            using var world = new World();
            world.Temp.Make("clienti/Rossi/desktop.ini", "clienti/Rossi/~$Contratto.docx", "clienti/node_modules/rossi/x.js");
            var catalog = world.NewCatalog();
            catalog.Scan("clienti");
            Check.Equal(8, Status(catalog, "clienti").EntryCount);
            Check.Equal(0, Search(catalog, "desktop").Count + Search(catalog, "docx").Count + Search(catalog, "node").Count);
        });

        runner.Test("invalid root lists and unknown ids are rejected", () =>
        {
            using var world = new World();
            var filter = NameFilter.None;
            RootConfig Root(string id, string label = "L", string path = "/x") => new() { Id = id, Label = label, Path = path };
            Check.Throws<ArgumentException>(() => new Catalog([Root("a"), Root("a")], world.Data, filter), "duplicate id");
            Check.Throws<ArgumentException>(() => new Catalog([Root("../a")], world.Data, filter), "unsafe id");
            Check.Throws<ArgumentException>(() => new Catalog([Root("a", label: "")], world.Data, filter), "no label");
            Check.Throws<ArgumentException>(() => new Catalog([Root("a", path: "")], world.Data, filter), "no path");
            Check.Throws<ArgumentException>(() => world.NewCatalog().Scan("nope"), "unknown root");
            Check.Equal(0, new Catalog([], world.Data, filter).Current.EntryCount, "no roots at all is fine");
        });

        runner.Test("a cancelled scan changes nothing", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Check.Throws<OperationCanceledException>(() => catalog.Scan("clienti", cts.Token));
            Check.Equal(RootState.NotScannedYet, Status(catalog, "clienti").State);
            Check.True(!Status(catalog, "clienti").IsScanning, "not left in 'scanning'");
        });

        runner.Group("Background updates");

        runner.Test("the service scans every root at start and on request", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            var options = new IndexServiceOptions { MinScanInterval = TimeSpan.FromHours(1), UseWatchers = false };
            using (var service = new IndexService(catalog, [world.Clienti, world.Progetti], NameFilter.None, options))
            {
                service.Start();
                service.SetAttention(true);     // as with the search window open
                WaitUntil(() => catalog.GetStatuses().All(s => s.State == RootState.UpToDate), "first scan of both roots");
                Check.Sequence(["Clienti/Rossi/Contratti", "Progetti/Rossi/Contratti"], Search(catalog, "rossi contratti"));

                world.Temp.Make("progetti/Neri/");
                Thread.Sleep(200);
                Check.Equal(0, Search(catalog, "neri").Count, "no scan before the interval without a request");
                service.RefreshNow("progetti");
                WaitUntil(() => Search(catalog, "neri").Count == 1, "refresh on request");
            }
            world.Temp.Make("clienti/Dopo/");
            Thread.Sleep(200);
            Check.Equal(0, Search(catalog, "dopo").Count, "a disposed service does nothing");
        });

        runner.Test("periodic scans pick up changes without notifications", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            var options = new IndexServiceOptions { MinScanInterval = TimeSpan.FromMilliseconds(100), IntervalFactor = 1, UseWatchers = false };
            using var service = new IndexService(catalog, [world.Clienti, world.Progetti], NameFilter.None, options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitUntil(() => catalog.GetStatuses().All(s => s.State == RootState.UpToDate), "first scan");
            world.Temp.Make("clienti/Periodico/");
            WaitUntil(() => Search(catalog, "periodico").Count == 1, "periodic scan");
        });

        runner.Test("a root that is offline at start is picked up when it appears", () =>
        {
            using var world = new World();
            Directory.Move(world.Progetti.Path, world.Temp.PathOf("unplugged"));
            var catalog = world.NewCatalog();
            var options = new IndexServiceOptions { MinScanInterval = TimeSpan.FromMilliseconds(100), IntervalFactor = 1, UseWatchers = false };
            using var service = new IndexService(catalog, [world.Clienti, world.Progetti], NameFilter.None, options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitUntil(() => Status(catalog, "clienti").State == RootState.UpToDate
                            && Status(catalog, "progetti").State == RootState.Unavailable, "one root indexed, the other reported offline");
            Directory.Move(world.Temp.PathOf("unplugged"), world.Progetti.Path);
            WaitUntil(() => Search(catalog, "verdi piano").Count == 1, "the root is indexed once it is back");
        });

        runner.Test("scan timing: notifications get the same budget as periodic scans", () =>
        {
            var options = new IndexServiceOptions();        // 5 min, factor 20, gap 10 s
            var s = TimeSpan.FromSeconds(1);
            Check.Equal(10 * s, options.NotificationGap(TimeSpan.Zero), "never scanned: the minimum gap");
            Check.Equal(10 * s, options.NotificationGap(0.1 * s), "quick scan: the minimum gap");
            Check.Equal(640 * s, options.NotificationGap(32 * s), "a 32 s scan waits 20 times as long, not twice");
            Check.Equal(300 * s, options.PeriodicInterval(0.1 * s), "quick scan: the configured interval");
            Check.Equal(640 * s, options.PeriodicInterval(32 * s), "slow scan: 20 times its duration");
            Check.Equal(7200 * s, options.PeriodicInterval(2400 * s, UpdateMode.Frequent), "frequent: a 40 minute scan every two hours");
            Check.Equal(300 * s, options.PeriodicInterval(32 * s, UpdateMode.Frequent), "frequent: never below the configured interval");
            Check.Equal(96 * s, options.NotificationGap(32 * s, UpdateMode.Frequent), "frequent: three times the duration");
            Check.Equal(TimeSpan.Zero, options.FolderUpdateGap(TimeSpan.Zero), "folders: no wait after an instant update");
            Check.Equal(8 * s, options.FolderUpdateGap(0.4 * s), "folders: 20 times what the update took");
            Check.True(options.NotificationGap(32 * s) >= 20 * (32 * s), "at most about 5% of the time is spent scanning");

            options.IntervalFactor = 0;
            Check.Equal(32 * s, options.NotificationGap(32 * s), "a factor below 1 counts as 1");
            Check.Equal(10 * s, options.NotificationGap(-5 * s), "a negative duration counts as zero");
        });

        runner.Test("a reported change reads only the folder concerned, not the whole archive", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            var options = new IndexServiceOptions { MinScanInterval = TimeSpan.FromHours(1), WatcherDebounce = TimeSpan.FromMilliseconds(10), UseWatchers = false };
            using var service = new IndexService(catalog, [world.Clienti], NameFilter.None, options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitUntil(() => Status(catalog, "clienti").State == RootState.UpToDate && !Status(catalog, "clienti").IsScanning, "first scan");
            int scans = ScanCount(world), calls = world.Lister.Calls;

            world.Temp.Make("clienti/Rossi/Fatture/2024/Arrivata.pdf");
            service.ReportChange("clienti", world.Temp.PathOf("clienti/Rossi/Fatture/2024/Arrivata.pdf"));
            WaitUntil(() => Search(catalog, "arrivata").Count == 1, "the new file is found");
            Check.Equal(calls + 1, world.Lister.Calls, "one folder was read");
            Check.Equal(scans, ScanCount(world), "and no complete scan was made");

            // Lost notifications ("something changed, somewhere") bring a complete scan forward instead.
            world.Temp.Make("clienti/Bianchi/Persa.pdf");
            service.ReportChange("clienti", null);
            WaitUntil(() => Search(catalog, "persa").Count == 1, "complete scan after lost notifications", seconds: 30);
            WaitUntil(() => ScanCount(world) == scans + 1, "one complete scan, logged when it ends");
        });

        runner.Test("reading folders stays within its time budget, but a refresh on request is immediate", () =>
        {
            using var world = new World();
            // Reading this folder takes at least 100 ms; with factor 20 the next update of folders may
            // start 2 s after it ended.
            world.Lister.Delays[world.Temp.PathOf("clienti/Bianchi")] = TimeSpan.FromMilliseconds(100);
            var catalog = world.NewCatalog();
            var options = new IndexServiceOptions { MinScanInterval = TimeSpan.FromHours(1), IntervalFactor = 20, WatcherDebounce = TimeSpan.FromMilliseconds(10), UseWatchers = false };
            using var service = new IndexService(catalog, [world.Clienti], NameFilter.None, options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitUntil(() => Status(catalog, "clienti").State == RootState.UpToDate && !Status(catalog, "clienti").IsScanning, "first scan");

            world.Temp.Make("clienti/Bianchi/Primo.pdf");
            service.ReportChange("clienti", world.Temp.PathOf("clienti/Bianchi/Primo.pdf"));
            WaitUntil(() => Search(catalog, "primo").Count == 1, "first update");
            world.Temp.Make("clienti/Rossi/Secondo.pdf");
            service.ReportChange("clienti", world.Temp.PathOf("clienti/Rossi/Secondo.pdf"));
            Thread.Sleep(1000);
            Check.Equal(0, Search(catalog, "secondo").Count, "no new update one second later: still inside the budget");
            WaitUntil(() => Search(catalog, "secondo").Count == 1, "it starts once the budget allows it", seconds: 10);

            world.Temp.Make("clienti/Rossi/Terzo.pdf");
            service.ReportChange("clienti", world.Temp.PathOf("clienti/Rossi/Terzo.pdf"));
            service.RefreshNow("clienti");
            WaitUntil(() => Search(catalog, "terzo").Count == 1, "a refresh on request does not wait", seconds: 3);
        });

        runner.Test("changes inside FolderLeap's own data folder cause no reading at all", () =>
        {
            using var world = new World();
            // The data folder lies inside the archive, as when a whole drive is indexed.
            string data = world.Temp.PathOf("clienti/AppData/FolderLeap");
            world.Temp.Make("clienti/AppData/FolderLeap/", "clienti/AppData/FolderLeap-altro/");
            var catalog = new Catalog([world.Clienti], data, NameFilter.None, world.Lister, log: m => { lock (world.Log) world.Log.Add(m); });
            var options = new IndexServiceOptions { MinScanInterval = TimeSpan.FromHours(1), IntervalFactor = 1, WatcherDebounce = TimeSpan.FromMilliseconds(10), UseWatchers = false };
            using var service = new IndexService(catalog, [world.Clienti], NameFilter.None, options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitUntil(() => Status(catalog, "clienti").State == RootState.UpToDate && !Status(catalog, "clienti").IsScanning, "first scan");
            Check.True(File.Exists(Path.Combine(data, "index-clienti.bin")), "the index file is written inside the archive");
            Check.Equal(1, Search(catalog, "folderleap altro").Count, "the data folder itself is still indexed like any other");
            int calls = world.Lister.Calls;

            service.ReportChange("clienti", Path.Combine(data, "index-clienti.bin"));
            service.ReportChange("clienti", Path.Combine(data, "log.txt"));
            service.ReportChange("clienti", data);
            service.ReportChange("clienti", data + Path.DirectorySeparatorChar);
            Thread.Sleep(300);
            Check.Equal(calls, world.Lister.Calls, "own files: nothing is read");

            world.Temp.Make("clienti/AppData/FolderLeap-altro/x.pdf");
            service.ReportChange("clienti", Path.Combine(data + "-altro", "x.pdf"));
            WaitUntil(() => Search(catalog, "x pdf").Count == 1, "a sibling folder with the same prefix is not ours", seconds: 5);
        });

        runner.Test("inside a folder or not: prefixes, separators, case", () =>
        {
            char sep = Path.DirectorySeparatorChar;
            string folder = $"{sep}users{sep}anna{sep}AppData{sep}FolderLeap";
            Check.True(PathScope.Contains(folder, folder), "the folder itself");
            Check.True(PathScope.Contains(folder, folder + sep), "with a trailing separator");
            Check.True(PathScope.Contains(folder + sep, folder), "container with a trailing separator");
            Check.True(PathScope.Contains(folder, folder + sep + "index-a.bin"), "a file inside");
            Check.True(PathScope.Contains(folder, folder + sep + "a" + sep + "b"), "deeper");
            Check.True(!PathScope.Contains(folder, folder + "Drop" + sep + "x"), "sibling with the same prefix");
            Check.True(!PathScope.Contains(folder, folder + "2"), "sibling file with the same prefix");
            Check.True(!PathScope.Contains(folder, $"{sep}users{sep}anna{sep}AppData"), "the parent is not inside");
            Check.True(!PathScope.Contains(folder, ""), "empty path");
            Check.True(!PathScope.Contains("", folder), "empty folder");

            string upper = folder.ToUpperInvariant() + sep + "LOG.TXT";
            Check.True(PathScope.Contains(folder, upper, ignoreCase: true), "Windows rule: case does not matter");
            Check.True(!PathScope.Contains(folder, upper, ignoreCase: false), "case-sensitive file systems");
            Check.Equal(OperatingSystem.IsWindows(), PathScope.Contains(folder, upper), "default follows the platform");

            Check.True(PathScope.Contains(sep.ToString(), sep + "users"), "a root contains everything under it");
            if (OperatingSystem.IsWindows())
                Check.True(PathScope.Contains(@"C:\", @"C:\Users\anna"), "a drive root contains everything on it");
        });

        runner.Test("a file system notification brings the next scan forward", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            var options = new IndexServiceOptions
            {
                MinScanInterval = TimeSpan.FromHours(1),
                WatcherDebounce = TimeSpan.FromMilliseconds(100),
                WatcherMinGap = TimeSpan.FromMilliseconds(100),
            };
            using var service = new IndexService(catalog, [world.Clienti, world.Progetti], new NameFilter(AppConfig.DefaultExcludeNames), options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitUntil(() => catalog.GetStatuses().All(s => s.State == RootState.UpToDate), "first scan");
            Thread.Sleep(300);      // let the watchers settle
            world.Temp.Make("clienti/Rossi/Fatture/2025/Segnalato.pdf");
            try
            {
                WaitUntil(() => Search(catalog, "segnalato").Count == 1, "scan after a notification", seconds: 15);
            }
            catch (CheckException)
            {
                // Notifications are an optimization and are not available everywhere (see spec, section 2).
                throw new SkipException("no file system notification arrived on this machine within 15 s");
            }
        });
    }
}
