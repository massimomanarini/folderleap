using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace FolderLeap.Core.Tests;

/// <summary>Indexing in steps, interruptions, folders that do not answer, updates of single folders.</summary>
public static class IndexingTests
{
    sealed class World : IDisposable
    {
        public readonly TempFolder Temp = new();
        public readonly MemoryArchive Archive;
        public readonly RootConfig Root;
        public readonly List<string> Log = [];
        public readonly CatalogOptions Options = new()
        {
            PartialPublishGap = TimeSpan.Zero,
            CheckpointGap = TimeSpan.Zero,
            SaveDelay = TimeSpan.FromHours(1),
            Walk = new WalkOptions { Tick = TimeSpan.FromMilliseconds(10), FolderTimeout = TimeSpan.FromSeconds(20) },
        };

        public World(params string[] paths)
        {
            Archive = new MemoryArchive(paths);
            Root = new RootConfig { Id = "segreto", Label = "Riservato", Path = Archive.Root };
        }

        public string Data => Temp.Root;

        public Catalog NewCatalog(NameFilter? filter = null) =>
            new([Root], Data, filter ?? NameFilter.None, Archive, null, m => { lock (Log) Log.Add(m); }, Options);

        public void Dispose() => Temp.Dispose();
    }

    static readonly string[] Sample =
    [
        "Rossi/Contratti/Contratto fornitura.pdf", "Rossi/Contratti/2024/vecchio.pdf", "Rossi/Fatture/2024/Nota credito.pdf",
        "Bianchi/Contratti/", "Bianchi/piano.pdf", "Verdi/Lavori/Foto/a.jpg", "Verdi/Lavori/Foto/b.jpg", "leggimi.txt",
    ];

    static List<string> Search(Catalog catalog, string query)
    {
        var view = catalog.Current;
        return view.Search(query, 50).Select(h => view.DisplayPathOf(h.Id, "/", includeRootLabel: false)).ToList();
    }

    static List<string> Indexed(Catalog catalog)
    {
        // The whole content of the index, in its own order: the one a complete scan gives.
        var snapshot = catalog.ToSnapshot(catalog.RootIds[0]);
        return snapshot is null ? [] : MemoryArchive.Paths(snapshot);
    }

    static RootStatus Status(Catalog catalog) => catalog.GetStatuses()[0];

    static void WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new CheckException($"timed out waiting for: {what}");
            Thread.Sleep(10);
        }
    }

    static RootSnapshot Scan(MemoryArchive archive, NameFilter? filter = null)
    {
        var result = new DirectoryScanner(archive, filter ?? NameFilter.None).Scan(archive.Root);
        Check.Equal(ScanStatus.Completed, result.Status);
        return result.Snapshot!;
    }

    /// <summary>A valid index file exactly as version 0.1.0 wrote it, built by hand from the documented layout.</summary>
    static byte[] IndexFileOfVersion010(string rootPath, (int Parent, bool Dir, string Name)[] entries)
    {
        using var stream = new MemoryStream();
        void Int32(int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); stream.Write(b); }
        void Text(string s) { Int32(s.Length); stream.Write(Encoding.Unicode.GetBytes(s)); }
        stream.Write("FLIX"u8);
        Int32(1);
        Span<byte> ticks = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(ticks, new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc).Ticks);
        stream.Write(ticks);
        Text(rootPath);
        Int32(entries.Length);
        foreach (var (parent, dir, name) in entries)
        {
            Int32(parent);
            stream.WriteByte(dir ? (byte)1 : (byte)0);
            Text(name);
        }
        byte[] body = stream.ToArray();
        return [.. body, .. SHA256.HashData(body)];
    }

    public static void Register(TestRunner runner)
    {
        runner.Group("Indexing in steps: order, interruption, resuming");

        runner.Test("a walk by levels gives the list of version 0.1.0, whatever order the folders are read in", () =>
        {
            var random = new Random(11);
            for (int round = 0; round < 40; round++)
            {
                var archive = new MemoryArchive().Randomize(random, random.Next(1, 300));
                archive.AddLink("Rossi/collegamento");
                var filter = round % 2 == 0 ? NameFilter.None : new NameFilter(["nota*", "Verdi"]);
                var snapshot = Scan(archive, filter);
                Check.Sequence(archive.ExpectedOrder(filter), MemoryArchive.Paths(snapshot), $"round {round}");
                Check.True(snapshot.ContentEquals(Scan(archive, filter)), "two scans of the same content are identical");
            }
        });

        runner.Test("upper levels are read first", () =>
        {
            var archive = new MemoryArchive("a/b/c/d.txt", "z/y/x.txt", "m.txt");
            Scan(archive);
            Check.Sequence(new[] { "", "a", "z", "a/b", "z/y", "a/b/c" }.Select(archive.PathOf), archive.Read);
        });

        runner.Test("what has been found can be searched while the first indexing goes on", () =>
        {
            using var world = new World(Sample);
            using var gate = new ManualResetEventSlim(false);
            world.Archive.Blocks[world.Archive.PathOf("Verdi/Lavori")] = gate;
            var catalog = world.NewCatalog();
            int changes = 0;
            catalog.Changed += () => Interlocked.Increment(ref changes);
            var scan = Task.Run(() => catalog.Scan("segreto"));

            WaitUntil(() => Search(catalog, "rossi contratti").Count > 0, "upper levels searchable during the scan");
            Check.Sequence(["Verdi"], Search(catalog, "verdi"), "a folder not read yet is found by its name");
            var status = Status(catalog);
            Check.True(status.IsScanning && !status.HasCompleteIndex, "first indexing in progress, index not complete");
            Check.Equal(RootState.NotScannedYet, status.State);
            Check.True(status.IndexTimeUtc is null, "no complete index, so no index time");
            Check.True(status.ScanEntries >= 5 && status.ScanFolders >= 3, $"progress is reported: {status.ScanEntries} entries, {status.ScanFolders} folders");
            Check.True(!File.Exists(catalog.IndexFilePath("segreto")), "a partial result is never written as an index");
            Check.True(Volatile.Read(ref changes) >= 2, "the window is told when more can be searched");

            gate.Set();
            Check.Equal(ScanOutcome.Updated, scan.Result);
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(catalog));
            status = Status(catalog);
            Check.True(status.HasCompleteIndex && !status.IsScanning && status.State == RootState.UpToDate, "complete at the end");
            Check.True(File.Exists(catalog.IndexFilePath("segreto")) && !File.Exists(catalog.PartialFilePath("segreto")),
                "the complete index is saved and the partial file is gone");
        });

        runner.Test("interrupted and resumed at any point, the result is the one of an uninterrupted scan", () =>
        {
            var random = new Random(5);
            for (int round = 0; round < 25; round++)
            {
                using var world = new World();
                world.Archive.Randomize(random, random.Next(20, 250));
                var expected = world.Archive.ExpectedOrder();
                int folders = world.Archive.AllFolders().Count;
                int totalCalls = 0, sessions = 0;
                while (true)
                {
                    // A new program each time: only the files in the data folder carry over.
                    var catalog = world.NewCatalog();
                    catalog.LoadSaved();
                    using var cancel = new CancellationTokenSource();
                    int stopAfter = random.Next(1, Math.Max(2, folders / 2));
                    world.Archive.ClearCalls();
                    world.Archive.OnList = _ => { if (world.Archive.Calls >= stopAfter) cancel.Cancel(); };
                    sessions++;
                    try
                    {
                        Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto", cancel.Token));
                        totalCalls += world.Archive.Calls;
                        Check.Sequence(expected, Indexed(catalog), $"round {round} after {sessions} sessions");
                        Check.True(SnapshotFile.TryLoad(catalog.IndexFilePath("segreto"), world.Archive.Root)!.ContentEquals(Scan(world.Archive)),
                            "saved index equals an uninterrupted scan");
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        totalCalls += world.Archive.Calls;
                        Check.True(!Status(catalog).HasCompleteIndex, "an interrupted indexing is not complete");
                        Check.True(!File.Exists(catalog.IndexFilePath("segreto")), "and is not saved as an index");
                        var found = Indexed(catalog);
                        Check.True(found.All(expected.Contains), "what was found stays searchable");
                    }
                    Check.True(sessions < 500, "the indexing makes progress at every session");
                }
                // A folder being read when the program stops is read again: one per session at most.
                Check.True(totalCalls <= folders + sessions, $"round {round}: {totalCalls} readings for {folders} folders in {sessions} sessions: nothing starts over");
            }
        });

        runner.Test("after a restart the unfinished indexing is searchable, is not a complete index, and continues", () =>
        {
            using var world = new World(Sample);
            using var cancel = new CancellationTokenSource();
            // The program stops while this folder is being read: what the call delivers afterwards is discarded.
            world.Archive.OnList = path => { if (path == world.Archive.PathOf("Rossi/Contratti")) { cancel.Cancel(); Thread.Sleep(500); } };
            var first = world.NewCatalog();
            Check.Throws<OperationCanceledException>(() => first.Scan("segreto", cancel.Token));
            Check.True(File.Exists(first.PartialFilePath("segreto")), "progress saved when the program stops");
            Check.True(SnapshotFile.TryLoad(first.PartialFilePath("segreto"), world.Archive.Root) is null, "the partial file is not readable as an index");

            world.Archive.OnList = null;
            world.Archive.ClearCalls();
            var second = world.NewCatalog();
            second.LoadSaved();
            Check.Sequence(["Rossi/Contratti"], Search(second, "rossi contratti"), "searchable at once after the restart");
            Check.Equal(0, Search(second, "fornitura").Count, "deeper levels were not read yet");
            var status = Status(second);
            Check.True(!status.HasCompleteIndex && status.IndexTimeUtc is null && status.State == RootState.NotScannedYet, "not taken for a complete index");
            Check.True(status.EntryCount > 0, "entries found so far are counted");
            UiText.SetLanguage("en");
            Check.True(StatusText.Summary([status], DateTime.UtcNow).Contains("first indexing not finished"), "the status says it is not finished");

            Check.Equal(ScanOutcome.Updated, second.Scan("segreto"));
            Check.Equal(0, world.Archive.CallsFor(""), "the root is not read again");
            Check.Equal(0, world.Archive.CallsFor("Bianchi"), "folders read before the interruption are not read again");
            Check.Equal(1, world.Archive.CallsFor("Rossi/Contratti"), "the folder that was being read is read");
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(second));
            Check.True(Status(second).LastScanDuration > TimeSpan.Zero, "the duration covers all the sessions");
        });

        runner.Test("an unfinished indexing never replaces or stands in for a complete index", () =>
        {
            using var world = new World(Sample);
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            // A leftover partial file with much less in it, as an older interrupted attempt would leave.
            var small = new RootSnapshot(world.Archive.Root, DateTime.UtcNow, ["Bianchi", "leggimi.txt", "Rossi", "Verdi"], [-1, -1, -1, -1], [true, false, true, true]);
            byte[] unread = [FolderTree.UnreadPending, 0, FolderTree.UnreadPending, FolderTree.UnreadPending];
            PartialFile.Save(catalog.PartialFilePath("segreto"), new PartialScan(small, unread, TimeSpan.Zero, ""));

            var restarted = world.NewCatalog();
            restarted.LoadSaved();
            Check.True(Status(restarted).HasCompleteIndex, "the complete index wins");
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(restarted));

            // And the other way round: with only a partial file, a scan that then finds the archive empty
            // or much smaller is not judged against the partial count.
            File.Delete(catalog.IndexFilePath("segreto"));
            var third = world.NewCatalog();
            third.LoadSaved();
            Check.True(!Status(third).HasCompleteIndex && Status(third).EntryCount == 4, "partial loaded as partial");
            Check.Equal(ScanOutcome.Updated, third.Scan("segreto"), "the first complete scan is accepted as it is");
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(third));
        });

        runner.Test("a partial file for other exclusions, another folder, too old or damaged is not used", () =>
        {
            using var world = new World(Sample);
            var snapshot = new RootSnapshot(world.Archive.Root, DateTime.UtcNow, ["Rossi", "a.pdf"], [-1, 0], [true, false]);
            string file = Path.Combine(world.Data, "partial-x.bin");
            var partial = new PartialScan(snapshot, [FolderTree.UnreadSkipped, 0], TimeSpan.FromMinutes(7), "*.tmp");
            PartialFile.Save(file, partial);
            var now = DateTime.UtcNow;
            var loaded = PartialFile.TryLoad(file, world.Archive.Root, "*.tmp", now);
            Check.True(loaded is not null && loaded.Snapshot.ContentEquals(snapshot), "round trip");
            Check.Sequence(partial.Unread, loaded!.Unread);
            Check.Equal(TimeSpan.FromMinutes(7), loaded.Elapsed);
            Check.True(PartialFile.TryLoad(file, world.Archive.Root, "*.bak", now) is null, "other exclusions");
            Check.True(PartialFile.TryLoad(file, world.Archive.Root + "2", "*.tmp", now) is null, "another folder");
            Check.True(PartialFile.TryLoad(file, world.Archive.Root, "*.tmp", now.AddDays(31)) is null, "too old");
            byte[] bytes = File.ReadAllBytes(file);
            for (int i = 0; i < bytes.Length; i += 3)
            {
                byte[] damaged = (byte[])bytes.Clone();
                damaged[i] ^= 0x10;
                File.WriteAllBytes(file, damaged);
                Check.True(PartialFile.TryLoad(file, world.Archive.Root, "*.tmp", now) is null, $"damaged at byte {i}");
            }
            File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]);
            Check.True(PartialFile.TryLoad(file, world.Archive.Root, "*.tmp", now) is null, "truncated");
        });

        runner.Test("an index file written by version 0.1.0 is loaded as it is", () =>
        {
            using var world = new World(Sample);
            var catalog = world.NewCatalog();
            File.WriteAllBytes(catalog.IndexFilePath("segreto"), IndexFileOfVersion010(world.Archive.Root,
                [(-1, true, "Bianchi"), (-1, true, "Rossi"), (1, true, "Contratti"), (2, false, "Contratto fornitura.pdf")]));
            catalog.LoadSaved();
            Check.Sequence(["Rossi/Contratti/Contratto fornitura.pdf"], Search(catalog, "fornitura"));
            Check.True(Status(catalog).HasCompleteIndex, "it is a complete index");
            Check.Equal(new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc), Status(catalog).IndexTimeUtc);

            // The format written today is still that one, byte for byte.
            var snapshot = SnapshotFile.TryLoad(catalog.IndexFilePath("segreto"), world.Archive.Root)!;
            string copy = Path.Combine(world.Data, "copy.bin");
            SnapshotFile.Save(copy, snapshot);
            Check.Sequence(File.ReadAllBytes(catalog.IndexFilePath("segreto")), File.ReadAllBytes(copy), "same bytes");
        });

        runner.Group("Folders that do not answer, errors, structures that never end");

        runner.Test("a folder that never answers is skipped, counted, and read at a later scan", () =>
        {
            using var world = new World(Sample);
            world.Options.Walk.FolderTimeout = TimeSpan.FromMilliseconds(300);
            using var never = new ManualResetEventSlim(false);
            world.Archive.Blocks[world.Archive.PathOf("Rossi/Fatture")] = never;
            var catalog = world.NewCatalog();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            Check.True(watch.Elapsed < TimeSpan.FromSeconds(10), "the scan does not wait for it");
            var status = Status(catalog);
            Check.Equal(1, status.TimedOutDirectories, "counted");
            Check.Equal(1, status.FailedDirectories, "and reported with the folders not read");
            Check.Equal(1, status.BlockedReaders, "one call is still waiting");
            Check.Sequence(["Rossi/Fatture"], Search(catalog, "fatture"), "the folder itself is in the index");
            Check.Equal(0, Search(catalog, "credito").Count, "its content is not");
            Check.Sequence(["Verdi/Lavori/Foto"], Search(catalog, "foto"), "everything else was read");
            UiText.SetLanguage("en");
            Check.Equal("Riservato: 1 folders could not be read", StatusText.Summary([status], DateTime.UtcNow));

            // Still not answering: the content found before is kept, not lost.
            never.Set();
            WaitUntil(() => Status(catalog).BlockedReaders == 0, "the late call returns and its thread ends");
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            Check.Sequence(["Rossi/Fatture/2024/Nota credito.pdf"], Search(catalog, "credito"), "read once it answers");
            Check.Equal(0, Status(catalog).FailedDirectories);

            using var again = new ManualResetEventSlim(false);
            world.Archive.Blocks[world.Archive.PathOf("Rossi/Fatture")] = again;
            Check.Equal(ScanOutcome.Unchanged, catalog.Scan("segreto"), "not answering again: its previous content stays");
            Check.Equal(1, Status(catalog).TimedOutDirectories);
            again.Set();
        });

        runner.Test("a huge folder that keeps delivering entries is not taken for blocked", () =>
        {
            using var world = new World();
            for (int i = 0; i < 150; i++) world.Archive.Add($"grande/file {i:000}.pdf");
            world.Options.Walk.FolderTimeout = TimeSpan.FromMilliseconds(400);
            world.Archive.EntryDelay = TimeSpan.FromMilliseconds(8);        // over a second in all, a few ms at a time
            var catalog = world.NewCatalog();
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            Check.Equal(151, Status(catalog).EntryCount);
            Check.Equal(0, Status(catalog).TimedOutDirectories);
        });

        runner.Test("with too many calls that do not return, reading stops; it continues when the archive answers", () =>
        {
            using var world = new World("a/1.txt", "b/2.txt", "c/3.txt", "d/4.txt", "e/5.txt");
            world.Options.Walk.FolderTimeout = TimeSpan.FromMilliseconds(200);
            world.Options.Walk.MaxBlockedReaders = 2;
            using var never = new ManualResetEventSlim(false);
            foreach (var folder in new[] { "a", "b", "c", "d", "e" }) world.Archive.Blocks[world.Archive.PathOf(folder)] = never;
            var catalog = world.NewCatalog();
            Check.Equal(ScanOutcome.NotAnswering, catalog.Scan("segreto"));
            var status = Status(catalog);
            Check.Equal(RootState.NotAnswering, status.State);
            Check.Equal(2, status.BlockedReaders, "never more threads left behind than the limit");
            Check.True(!status.HasCompleteIndex, "not complete");
            foreach (var folder in new[] { "a", "b", "c", "d", "e" })
                Check.True(Indexed(catalog).Contains(folder + "/"), "what was found before stays searchable");
            UiText.SetLanguage("en");
            Check.True(StatusText.Summary([status], DateTime.UtcNow).Contains("not answering"), "the status says so");

            int calls = world.Archive.Calls;
            Check.Equal(ScanOutcome.NotAnswering, catalog.Scan("segreto"), "still at the limit: nothing more is started");
            Check.Equal(calls, world.Archive.Calls, "no new call was made");
            Check.Equal(2, Status(catalog).BlockedReaders);

            never.Set();
            WaitUntil(() => Status(catalog).BlockedReaders == 0, "the calls return");
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            Check.Equal(10, Status(catalog).EntryCount);
            Check.Equal(0, Status(catalog).FailedDirectories);
            Check.Equal(1, world.Archive.CallsFor(""), "continued, not started over");
        });

        runner.Test("folders given up in one session are tried again in the next, and the indexing still ends", () =>
        {
            using var world = new World("a/1.txt", "b/2.txt", "c/3.txt", "d/4.txt");
            world.Options.Walk.FolderTimeout = TimeSpan.FromMilliseconds(200);
            world.Options.Walk.MaxBlockedReaders = 2;
            using var never = new ManualResetEventSlim(false);
            world.Archive.Blocks[world.Archive.PathOf("a")] = never;
            world.Archive.Blocks[world.Archive.PathOf("b")] = never;
            var first = world.NewCatalog();
            Check.Equal(ScanOutcome.NotAnswering, first.Scan("segreto"));

            // After a restart no call is waiting any more. The two folders still do not answer.
            var second = world.NewCatalog();
            second.LoadSaved();
            Check.Equal(ScanOutcome.Updated, second.Scan("segreto"), "the rest is read and the indexing is complete");
            Check.Equal(6, Status(second).EntryCount);
            Check.Equal(2, Status(second).FailedDirectories, "the two folders are reported");
            never.Set();
        });

        runner.Test("closing the program does not wait for a call that never returns, and keeps what was found", () =>
        {
            using var world = new World(Sample);
            using var never = new ManualResetEventSlim(false);
            world.Archive.Blocks[world.Archive.PathOf("Verdi")] = never;
            var catalog = world.NewCatalog();
            var service = new IndexService(catalog, [world.Root], NameFilter.None, new IndexServiceOptions { UseWatchers = false });
            service.Start();
            WaitUntil(() => world.Archive.CallsFor("Verdi") == 1 && Search(catalog, "rossi").Count > 0, "the scan reaches the blocked folder");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            service.Dispose();
            Check.True(watch.Elapsed < TimeSpan.FromSeconds(4), $"closing took {watch.Elapsed.TotalSeconds:F1} s");
            Check.True(File.Exists(catalog.PartialFilePath("segreto")), "progress saved");
            never.Set();
        });

        runner.Test("an unexpected error in one folder does not stop the scan", () =>
        {
            using var world = new World(Sample);
            world.Archive.Failures[world.Archive.PathOf("Rossi/Contratti")] = () => new InvalidOperationException("Rossi secret detail");
            var catalog = world.NewCatalog();
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            var status = Status(catalog);
            Check.Equal(1, status.FailedDirectories);
            Check.Equal("InvalidOperationException x2", status.ErrorKinds, "type and count only; tried twice");
            Check.Sequence(["Bianchi/piano.pdf"], Search(catalog, "piano"));
        });

        runner.Test("a scan that fails says so, and never 'in progress'", () =>
        {
            using var world = new World(Sample);
            var catalog = world.NewCatalog();
            // Failures of single folders are absorbed; a failure of the program around them is not.
            var broken = new Catalog([world.Root], world.Data, NameFilter.None, new BrokenLister(), null, m => { lock (world.Log) world.Log.Add(m); }, world.Options);
            Check.Equal(ScanOutcome.Failed, broken.Scan("segreto"));
            var status = broken.GetStatuses()[0];
            Check.Equal(RootState.Failed, status.State);
            Check.True(!status.IsScanning, "not scanning");
            UiText.SetLanguage("en");
            var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
            string text = StatusText.Summary([status with { NextCheckUtc = now.AddMinutes(2) }], now, TimeZoneInfo.Utc);
            Check.Equal("Riservato: the last check stopped because of an error. Next attempt: at 12:02", text);
            UiText.SetLanguage("it");
            Check.Equal("Riservato: l'ultimo controllo si è fermato per un errore. Prossimo tentativo: alle 12:02",
                StatusText.Summary([status with { NextCheckUtc = now.AddMinutes(2) }], now, TimeZoneInfo.Utc));
            UiText.SetLanguage("en");
            lock (world.Log) Check.True(world.Log.Any(m => m.Contains("scan Failed")), "logged");
        });

        runner.Test("a structure that never ends stops at the depth limit, and is counted", () =>
        {
            using var world = new World();
            var catalog = new Catalog([world.Root], world.Data, NameFilter.None, new EndlessLister(), null, null, world.Options);
            world.Options.Walk.MaxDepth = 12;
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            var status = catalog.GetStatuses()[0];
            Check.Equal(1, status.TooDeepDirectories);
            Check.Equal(26, status.EntryCount, "13 levels of one folder and one file");
        });

        runner.Test("an archive with more entries than the limit stops there, and says so", () =>
        {
            using var world = new World();
            world.Archive.Randomize(new Random(3), 400);
            world.Options.Walk.MaxEntries = 50;
            var catalog = world.NewCatalog();
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            Check.True(Status(catalog).LimitReached, "limit reported");
            Check.True(Status(catalog).EntryCount < world.Archive.AllPaths().Count, "not everything was read");
        });

        runner.Test("the log names archives by number, never by their name, id or path", () =>
        {
            using var world = new World(Sample);
            world.Archive.Failures[world.Archive.PathOf("Rossi/Fatture")] = () => new IOException("Fatture is offline");
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            catalog.Scan("segreto");
            world.Archive.Add("Rossi/nuovo.pdf");
            catalog.UpdateFolders("segreto", [world.Archive.PathOf("Rossi")]);
            world.NewCatalog().LoadSaved();
            lock (world.Log)
            {
                Check.True(world.Log.Count >= 6, "something was logged");
                Check.True(world.Log.All(m => m.StartsWith("archive 1: ", StringComparison.Ordinal)), "neutral designation");
                foreach (string word in new[] { "segreto", "Riservato", "Rossi", "Fatture", "nuovo", world.Archive.Root })
                    Check.True(!world.Log.Any(m => m.Contains(word, StringComparison.OrdinalIgnoreCase)), $"the log contains '{word}'");
                Check.True(world.Log.Any(m => m.Contains("first indexing started")), "a line when a scan starts");
                Check.True(world.Log.Any(m => m.Contains("check started")), "also for later scans");
            }
        });

        runner.Group("Updates of single folders");

        runner.Test("only the folder concerned is read, and the index equals a complete scan", () =>
        {
            using var world = new World(Sample);
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            byte[] saved = File.ReadAllBytes(catalog.IndexFilePath("segreto"));
            var indexTime = Status(catalog).IndexTimeUtc;

            world.Archive.Add("Rossi/Contratti/Appena arrivato.pdf");
            world.Archive.Remove("Rossi/Contratti/2024");
            world.Archive.ClearCalls();
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Rossi/Contratti")]));
            Check.Sequence([world.Archive.PathOf("Rossi/Contratti")], world.Archive.Read, "one folder read, not the archive");
            Check.Sequence(["Rossi/Contratti/Appena arrivato.pdf"], Search(catalog, "arrivato"));
            Check.Equal(0, Search(catalog, "vecchio").Count, "what was removed is gone, with its content");
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(catalog), "same list as a complete scan");
            Check.Equal(indexTime, Status(catalog).IndexTimeUtc, "the time of the last complete check does not move");

            Check.Sequence(saved, File.ReadAllBytes(catalog.IndexFilePath("segreto")), "the file is not rewritten at every update");
            Check.True(catalog.SaveIfDue("segreto"), "not yet time to save");
            catalog.Flush();
            Check.Sequence(saved, File.ReadAllBytes(catalog.IndexFilePath("segreto")), "saving what changed does not write the large file again");
            Check.True(File.Exists(catalog.ChangesFilePath("segreto")), "what changed is in its own small file");
            Check.True(new FileInfo(catalog.ChangesFilePath("segreto")).Length < 400, "which holds the changed folder, not the archive");
            var restarted = world.NewCatalog();
            restarted.LoadSaved();
            Check.True(restarted.ToSnapshot("segreto")!.ContentEquals(Scan(world.Archive)), "saved when the program ends");
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(restarted), "and read back in the order of a complete scan");
            Check.Equal(ScanOutcome.Unchanged, catalog.Scan("segreto"), "a complete scan finds nothing to change");

            Check.Equal(UpdateOutcome.Unchanged, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Rossi")]));
        });

        runner.Test("new folders are read to the bottom; a missing or unknown folder is settled from the folder above", () =>
        {
            using var world = new World(Sample);
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            var before = catalog.Current;

            world.Archive.Add("Neri/Pratiche/2026/atto.pdf", "Neri/Pratiche/2026/Allegati/pianta.pdf");
            world.Archive.ClearCalls();
            // The notification is about something deep inside a folder the index does not know yet.
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Neri/Pratiche/2026")]));
            Check.Sequence(["Neri/Pratiche/2026/Allegati/pianta.pdf"], Search(catalog, "pianta"));
            Check.Equal(1, world.Archive.CallsFor(""), "the closest known folder is the root");
            Check.Equal(0, world.Archive.CallsFor("Rossi"), "known folders that were not asked for are not read");
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(catalog));
            Check.True(!ReferenceEquals(before, catalog.Current), "a new view was published");

            world.Archive.Remove("Verdi/Lavori");
            world.Archive.ClearCalls();
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Verdi/Lavori/Foto")]));
            Check.Sequence(new[] { "Verdi/Lavori/Foto", "Verdi/Lavori", "Verdi" }.Select(world.Archive.PathOf), world.Archive.Read,
                "a folder that is gone is removed by reading the folders above, one at a time");
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(catalog));

            // A path of a file, a path outside the archive, a path with different case.
            world.Archive.Add("Bianchi/Contratti/x.pdf");
            Check.Equal(UpdateOutcome.Unchanged, catalog.UpdateFolders("segreto", [world.Archive.Root + "-altro"]), "outside");
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("BIANCHI/contratti/x.pdf")]));
            Check.Sequence(["Bianchi/Contratti/x.pdf"], Search(catalog, "x pdf"));
        });

        runner.Test("random changes applied folder by folder give the index of a complete scan", () =>
        {
            var random = new Random(23);
            for (int round = 0; round < 12; round++)
            {
                using var world = new World();
                world.Archive.Randomize(random, 300);
                var catalog = world.NewCatalog();
                catalog.Scan("segreto");
                for (int step = 0; step < 12; step++)
                {
                    var changed = new List<string>();
                    for (int i = random.Next(1, 4); i > 0; i--)
                    {
                        var folders = world.Archive.AllFolders();
                        string folder = folders[random.Next(folders.Count)];
                        string prefix = folder.Length == 0 ? "" : folder + "/";
                        var inside = world.Archive.AllPaths().Where(p => p.StartsWith(prefix, StringComparison.Ordinal)
                            && p.TrimEnd('/').LastIndexOf('/') == prefix.Length - 1).ToList();
                        switch (random.Next(4))
                        {
                            case 0 when inside.Count > 0:
                                world.Archive.Remove(inside[random.Next(inside.Count)].TrimEnd('/'));       // one entry, with what it holds
                                break;
                            case 1:
                                world.Archive.Add($"{prefix}Nuova {step}/dentro/atto {i}.pdf", $"{prefix}Nuova {step}/b.pdf");
                                break;
                            default:
                                world.Archive.Add($"{prefix}arrivo {step} {i}.pdf");
                                break;
                        }
                        changed.Add(world.Archive.PathOf(folder));
                    }
                    var outcome = catalog.UpdateFolders("segreto", changed);
                    if (outcome == UpdateOutcome.HeldBack)
                    {
                        // Too much removed since the last complete scan: that is for a complete scan to accept.
                        catalog.Scan("segreto");
                        catalog.Scan("segreto");
                    }
                    Check.Sequence(world.Archive.ExpectedOrder(), Indexed(catalog), $"round {round}, step {step}, {outcome}");
                }
                Check.True(catalog.Scan("segreto") == ScanOutcome.Unchanged, "and a complete scan agrees");
            }
        });

        runner.Test("rule 3: an update never empties the index or removes more than a complete scan may", () =>
        {
            using var world = new World();
            for (int c = 0; c < 10; c++)
                for (int f = 0; f < 9; f++) world.Archive.Add($"Cliente {c}/doc {f}.pdf");      // 100 entries
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            var view = catalog.Current;
            var all = world.Archive.ExpectedOrder();

            // A cloud drive that is connected but not populated shows an empty root.
            var content = world.Archive.AllPaths();
            world.Archive.Clear();
            Check.Equal(UpdateOutcome.HeldBack, catalog.UpdateFolders("segreto", [world.Archive.Root]));
            Check.True(ReferenceEquals(view, catalog.Current), "the index did not change");
            Check.True(Status(catalog).UpdateHeldBack, "and the status says a check is needed");
            UiText.SetLanguage("en");
            Check.Equal("Riservato: many items seem to be missing, checking again", StatusText.Summary([Status(catalog)], DateTime.UtcNow));
            for (int i = 0; i < 3; i++) Check.Equal(ScanOutcome.KeptPreviousEmpty, catalog.Scan("segreto"), "nor does a complete scan accept it");
            Check.Sequence(all, Indexed(catalog));

            // Not connected at all.
            world.Archive.Mounted = false;
            Check.Equal(UpdateOutcome.RootUnavailable, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Cliente 1")]));
            Check.Sequence(all, Indexed(catalog));
            world.Archive.Mounted = true;
            world.Archive.Add(content.ToArray());
            Check.Equal(ScanOutcome.Unchanged, catalog.Scan("segreto"));
            Check.True(!Status(catalog).UpdateHeldBack, "a complete scan clears the warning");

            // Folders emptied one after the other: fine up to 30% of the archive, then no further.
            for (int c = 0; c < 3; c++)
            {
                for (int f = 0; f < 9; f++) world.Archive.Remove($"Cliente {c}/doc {f}.pdf");
                Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf($"Cliente {c}")]), $"folder {c}: 27 removed in all at most");
            }
            Check.Equal(73, Status(catalog).EntryCount);
            for (int f = 0; f < 9; f++) world.Archive.Remove($"Cliente 3/doc {f}.pdf");
            Check.Equal(UpdateOutcome.HeldBack, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Cliente 3")]), "36 would be more than 30%");
            Check.Equal(73, Status(catalog).EntryCount);
            Check.True(Indexed(catalog).Contains("Cliente 3/doc 5.pdf"), "still there");
            // Additions are never a problem, also when removals are held back.
            world.Archive.Add("Cliente 9/nuovo.pdf");
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Cliente 9")]));
            // The complete scan sees 65 of 74, more than 70%: accepted, and the count starts again.
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            Check.Equal(65, Status(catalog).EntryCount);

            // One removal that is by itself over the limit.
            for (int c = 4; c < 9; c++) world.Archive.Remove($"Cliente {c}");
            Check.Equal(UpdateOutcome.HeldBack, catalog.UpdateFolders("segreto", [world.Archive.Root]));
            Check.Equal(65, Status(catalog).EntryCount);
            Check.Equal(ScanOutcome.KeptPreviousDropNotConfirmed, catalog.Scan("segreto"), "the complete scan applies rule 3: two scans");
            Check.Equal(ScanOutcome.Updated, catalog.Scan("segreto"));
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(catalog));
        });

        runner.Test("a folder that cannot be read during an update keeps its content", () =>
        {
            using var world = new World(Sample);
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            var view = catalog.Current;
            world.Archive.Failures[world.Archive.PathOf("Rossi/Contratti")] = () => new IOException("network");
            world.Archive.Add("Bianchi/nuovo.pdf");
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Rossi/Contratti"), world.Archive.PathOf("Bianchi")]));
            Check.Sequence(["Rossi/Contratti/Contratto fornitura.pdf"], Search(catalog, "fornitura"), "kept");
            Check.Sequence(["Bianchi/nuovo.pdf"], Search(catalog, "nuovo"), "the other folder was updated");

            world.Archive.Failures[world.Archive.PathOf("Rossi/Contratti")] = () => new UnauthorizedAccessException();
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Rossi/Contratti")]));
            Check.Equal(0, Search(catalog, "fornitura").Count, "what the user may no longer see goes away, as in a complete scan");
        });

        runner.Test("no updates of single folders before the first indexing is complete", () =>
        {
            using var world = new World(Sample);
            using var cancel = new CancellationTokenSource();
            world.Archive.OnList = path => { if (path == world.Archive.PathOf("Rossi")) cancel.Cancel(); };
            var catalog = world.NewCatalog();
            Check.Throws<OperationCanceledException>(() => catalog.Scan("segreto", cancel.Token));
            world.Archive.OnList = null;
            Check.True(Status(catalog).EntryCount > 0 && !Status(catalog).HasCompleteIndex, "partial");
            Check.Equal(UpdateOutcome.NotReady, catalog.UpdateFolders("segreto", [world.Archive.Root]));
        });

        runner.Test("a folder updated while a complete scan runs is not lost when the scan ends", () =>
        {
            using var world = new World(Sample);
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            using var gate = new ManualResetEventSlim(false);
            using var reached = new ManualResetEventSlim(false);
            // The scan has already read Bianchi when it stops at Verdi; then Bianchi changes.
            world.Archive.OnList = path => { if (path == world.Archive.PathOf("Verdi")) { reached.Set(); gate.Wait(); } };
            var scan = Task.Run(() => catalog.Scan("segreto"));
            reached.Wait();
            world.Archive.OnList = null;
            world.Archive.Add("Bianchi/durante.pdf");
            Check.Equal(UpdateOutcome.Updated, catalog.UpdateFolders("segreto", [world.Archive.PathOf("Bianchi")]), "updates go on during a scan");
            Check.Equal(1, Search(catalog, "durante").Count);
            gate.Set();
            Check.Equal(ScanOutcome.Updated, scan.Result, "the scan read Bianchi before the change, and replaces the index");
            var touched = catalog.TakeTouchedFolders("segreto");
            Check.Sequence([world.Archive.PathOf("Bianchi")], touched, "the folder is handed back to be read again");
            Check.Equal(0, catalog.TakeTouchedFolders("segreto").Count, "once");
            catalog.UpdateFolders("segreto", touched);
            Check.Equal(1, Search(catalog, "durante").Count);
            Check.Sequence(world.Archive.ExpectedOrder(), Indexed(catalog));
        });

        runner.Test("a scan of a few thousand entries counts them all", () =>
        {
            using var world = new World();
            world.Archive.Randomize(new Random(2), 3000);
            var catalog = world.NewCatalog();
            catalog.Scan("segreto");
            Check.Equal(world.Archive.AllPaths().Count, Status(catalog).EntryCount);
        });
    }

    /// <summary>Breaks in a way the scan does not expect from a file system.</summary>
    sealed class BrokenLister : IDirectoryLister
    {
        public bool DirectoryExists(string path) => throw new InvalidOperationException("Riservato secret");
        public IEnumerable<DirectoryItem> List(string path) => throw new InvalidOperationException();
    }

    /// <summary>Every folder contains a file and a folder like itself, for ever, and nothing is marked as a link.</summary>
    sealed class EndlessLister : IDirectoryLister
    {
        public bool DirectoryExists(string path) => true;
        public IEnumerable<DirectoryItem> List(string path) => [new DirectoryItem("again", true, false), new DirectoryItem("file.txt", false, false)];
    }
}
