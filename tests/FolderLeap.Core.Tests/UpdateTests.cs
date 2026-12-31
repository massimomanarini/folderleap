namespace FolderLeap.Core.Tests;

/// <summary>Update modes and their timing, the service that applies them, and the texts that describe them.</summary>
public static class UpdateTests
{
    // Fixed zone, one hour ahead of UTC, so the tests give the same result everywhere.
    static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");
    static readonly DateTime Noon = new(2026, 12, 31, 11, 0, 0, DateTimeKind.Utc);       // 12:00 local
    static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    static ScheduleInput Input(UpdateMode mode, DateTime? indexTime, TimeSpan duration = default, RootState state = RootState.UpToDate,
        DateTime? lastAttempt = null, bool atStart = false, bool wanted = false, int failures = 0, string time = "13:00", DateTime? serviceStart = null) =>
        new(mode, TimeOnly.ParseExact(time, "HH:mm"), state, indexTime is not null, indexTime, duration, lastAttempt, failures, atStart, wanted,
            serviceStart ?? Noon.AddHours(-3));

    static DateTime? Next(ScheduleInput input, DateTime? now = null, IndexServiceOptions? options = null) =>
        UpdateSchedule.NextFullScan(input, options ?? new IndexServiceOptions(), Zone, now ?? Noon);

    sealed class World : IDisposable
    {
        public readonly TempFolder Temp = new();
        public readonly MemoryArchive Archive = new(
            "Rossi/Contratti/Contratto.pdf", "Rossi/Fatture/2024/Nota.pdf", "Bianchi/Contratti/", "Verdi/piano.pdf");
        public readonly RootConfig Root;
        public readonly List<string> Log = [];
        public readonly IndexServiceOptions Options = new()
        {
            MinScanInterval = TimeSpan.FromHours(1),
            WatcherDebounce = TimeSpan.FromMilliseconds(10),
            FreshenDelay = TimeSpan.FromMilliseconds(10),
            UseWatchers = false,
            AutomaticStartDelay = TimeSpan.Zero,
        };

        public World(UpdateMode mode = UpdateMode.Automatic)
        {
            Root = new RootConfig { Id = "a", Label = "Archivio", Path = Archive.Root, Mode = mode };
        }

        public Catalog NewCatalog() => new([Root], Temp.Root, NameFilter.None, Archive, null, m => { lock (Log) Log.Add(m); },
            new CatalogOptions { Walk = new WalkOptions { Tick = TimeSpan.FromMilliseconds(10) } });

        public int Scans { get { lock (Log) return Log.Count(m => m.Contains(": scan ", StringComparison.Ordinal)); } }

        public void Dispose() => Temp.Dispose();
    }

    /// <summary>The real disk, on a drive of a kind chosen by the test.</summary>
    sealed class OnDrive(VolumeFacts? volume) : IDirectoryLister, IVolumeInfo
    {
        public bool DirectoryExists(string path) => FileSystemLister.Instance.DirectoryExists(path);
        public IEnumerable<DirectoryItem> List(string path) => FileSystemLister.Instance.List(path);
        public VolumeFacts? Describe(string path) => volume;
    }

    static int Found(Catalog catalog, string query) => catalog.Current.Search(query, 50).Count;

    static void WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new CheckException($"timed out waiting for: {what}");
            Thread.Sleep(10);
        }
    }

    static void WaitIdle(Catalog catalog) =>
        WaitUntil(() => catalog.GetStatuses().All(s => s.HasCompleteIndex && !s.IsScanning), "indexing complete");

    public static void Register(TestRunner runner)
    {
        runner.Group("Update modes: when a complete scan is due");

        runner.Test("the first indexing is automatic in every mode, and is tried again until it is complete", () =>
        {
            foreach (var mode in Enum.GetValues<UpdateMode>())
            {
                Check.Equal(DateTime.MinValue, Next(Input(mode, null)), $"{mode}: at once");
                Check.Equal(Noon.AddMinutes(4), Next(Input(mode, null, state: RootState.Unavailable, lastAttempt: Noon.AddMinutes(-1))), $"{mode}: not reachable, every 5 minutes");
                Check.Equal(Noon.AddSeconds(30), Next(Input(mode, null, state: RootState.NotAnswering, lastAttempt: Noon.AddSeconds(-30))), $"{mode}: not answering, every minute");
                Check.Equal(DateTime.MinValue, Next(Input(mode, null, state: RootState.NotScannedYet, lastAttempt: Noon)), $"{mode}: interrupted, at once");
            }
        });

        runner.Test("automatic: at program start, then at 20 times the duration of the last scan", () =>
        {
            var ended = Noon.AddMinutes(-10);
            Check.Equal(Noon.AddHours(-3) + 2 * Minute, Next(Input(UpdateMode.Automatic, ended, atStart: true)),
                "at program start: two minutes after it, the saved index answers meanwhile");
            Check.Equal(DateTime.MinValue, Next(Input(UpdateMode.Automatic, null, atStart: true)), "but a first indexing starts at once");
            Check.Equal(ended + 5 * Minute, Next(Input(UpdateMode.Automatic, ended, TimeSpan.FromSeconds(2), lastAttempt: ended)), "quick scan: every 5 minutes");
            Check.Equal(ended + 800 * Minute, Next(Input(UpdateMode.Automatic, ended, 40 * Minute, lastAttempt: ended)), "40 minute scan: 13 hours and 20 minutes later");
            Check.Equal(ended + 800 * Minute, Next(Input(UpdateMode.Automatic, ended, 40 * Minute, lastAttempt: ended, wanted: true)),
                "lost notifications obey the same budget");
            Check.Equal(ended + TimeSpan.FromSeconds(40), Next(Input(UpdateMode.Automatic, ended, TimeSpan.FromSeconds(2), lastAttempt: ended, wanted: true)),
                "on a quick archive they bring the scan forward");
            Check.Equal(ended + 5 * Minute, Next(Input(UpdateMode.Automatic, ended, TimeSpan.FromSeconds(2))),
                "after a change of settings: from the last complete scan, not at once");
        });

        runner.Test("automatic, where notifications can be trusted: a complete scan every six hours, never sooner than the budget", () =>
        {
            var ended = Noon.AddMinutes(-10);
            var quick = TimeSpan.FromSeconds(32);
            Check.Equal(ended + TimeSpan.FromSeconds(640), Next(Input(UpdateMode.Automatic, ended, quick, lastAttempt: ended)), "not trusted: 20 times the scan, as before");
            Check.Equal(ended + 360 * Minute, Next(Input(UpdateMode.Automatic, ended, quick, lastAttempt: ended) with { Trusted = true }), "trusted: six hours");
            Check.Equal(ended + 800 * Minute, Next(Input(UpdateMode.Automatic, ended, 40 * Minute, lastAttempt: ended) with { Trusted = true }),
                "a scan of 40 minutes: the budget asks for more than six hours, and wins");
            Check.Equal(Noon.AddHours(-3) + 2 * Minute, Next(Input(UpdateMode.Automatic, ended, quick, atStart: true) with { Trusted = true }),
                "the scan at program start stays: nobody was watching while the program was not running");
            Check.Equal(ended + 5 * Minute, Next(Input(UpdateMode.Frequent, ended, quick, lastAttempt: ended) with { Trusted = true }), "frequent stays frequent: it is an explicit choice");
            Check.Equal(Next(Input(UpdateMode.Daily, ended, quick, lastAttempt: ended)), Next(Input(UpdateMode.Daily, ended, quick, lastAttempt: ended) with { Trusted = true }), "once a day is not touched");
            Check.Equal(null, Next(Input(UpdateMode.Manual, ended, quick, lastAttempt: ended) with { Trusted = true }), "nor only on request");
            Check.Equal(ended + TimeSpan.FromSeconds(640), Next(Input(UpdateMode.Automatic, ended, quick, RootState.DropNotConfirmed, lastAttempt: ended) with { Trusted = true }),
                "the scan that can confirm a drop does not wait six hours");
        });

        runner.Test("which notifications are trusted: a fixed NTFS or ReFS drive with nothing lost, decided on facts", () =>
        {
            var ntfs = new VolumeFacts("Fixed", "NTFS");
            Check.Equal((true, "fixed drive, NTFS"), NotificationTrust.Evaluate(ntfs, "on", false));
            Check.True(NotificationTrust.Evaluate(new VolumeFacts("Fixed", "ReFS"), "on", false).Trusted, "ReFS");
            Check.True(!NotificationTrust.Evaluate(null, "on", false).Trusted, "no answer about the drive: the schedule of 0.1.1");
            Check.Equal((false, "fixed drive, FAT32"), NotificationTrust.Evaluate(new VolumeFacts("Fixed", "FAT32"), "on", false),
                "a cloud drive in streaming has a letter and looks local, but is not NTFS");
            Check.True(!NotificationTrust.Evaluate(new VolumeFacts("Network", "NTFS"), "on", false).Trusted, "network");
            Check.True(!NotificationTrust.Evaluate(new VolumeFacts("Removable", "NTFS"), "on", false).Trusted, "removable");
            Check.True(!NotificationTrust.Evaluate(new VolumeFacts("Network", ""), "on", false).Trusted, "a share");
            Check.True(!NotificationTrust.Evaluate(ntfs, "off", false).Trusted, "notifications off");
            Check.True(!NotificationTrust.Evaluate(ntfs, "IOException", false).Trusted, "notifications refused");
            var lost = NotificationTrust.Evaluate(ntfs, "on", true);
            Check.True(!lost.Trusted && lost.Reason.Contains("missed", StringComparison.Ordinal), "something was lost: not until a complete scan");
        });

        runner.Test("frequent: a scan takes up to a quarter of the time", () =>
        {
            var ended = Noon.AddMinutes(-10);
            Check.Equal(ended + 120 * Minute, Next(Input(UpdateMode.Frequent, ended, 40 * Minute, lastAttempt: ended)), "40 minute scan: two hours later");
            Check.Equal(ended + 5 * Minute, Next(Input(UpdateMode.Frequent, ended, TimeSpan.FromSeconds(10), lastAttempt: ended)), "never below the configured interval");
            Check.Equal(DateTime.MinValue, Next(Input(UpdateMode.Frequent, ended, atStart: true)), "at program start");
        });

        runner.Test("once a day: at the chosen time, or as soon as possible when it was missed", () =>
        {
            DateTime At(int day, int hour, int minute = 0) => new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-1);   // local to UTC
            // Scanned yesterday at 13:00. Now it is 12:00: today's scan is at 13:00.
            Check.Equal(At(31, 13), Next(Input(UpdateMode.Daily, At(30, 13, 20), atStart: true)), "not yet time, also at program start");
            // 13:05 and the program has been running all morning: due since 13:00.
            Check.Equal(At(31, 13), Next(Input(UpdateMode.Daily, At(30, 13, 20)), now: At(31, 13, 5)), "due");
            // Done at 13:00 today: next one tomorrow.
            Check.Equal(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc), Next(Input(UpdateMode.Daily, At(31, 13, 20)), now: At(31, 15)), "tomorrow");
            // The PC was off at 13:00; the program starts at 16:00. The scan waits five minutes, then runs.
            var late = Input(UpdateMode.Daily, At(30, 13, 20), serviceStart: At(31, 16));
            Check.Equal(At(31, 16, 5), Next(late, now: At(31, 16, 1)), "missed: shortly after the program starts");
            Check.Equal(At(31, 16, 5), Next(late, now: At(31, 18)), "and still due later");
            // Off for a week: one scan, not seven.
            Check.Equal(At(31, 16, 5), Next(Input(UpdateMode.Daily, At(24, 13, 20), serviceStart: At(31, 16)), now: At(31, 16, 1)));
            // A scan that started late and ended after 13:00 counts for today.
            Check.Equal(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc), Next(Input(UpdateMode.Daily, At(31, 13, 30)), now: At(31, 13, 31)));
            // Lost notifications do not bring it forward: one complete scan a day.
            Check.Equal(At(31, 13), Next(Input(UpdateMode.Daily, At(30, 13, 20), wanted: true, lastAttempt: At(30, 13, 20))));
            // Not reachable at 13:00: tried again every five minutes until it is done.
            Check.Equal(At(31, 13, 6), Next(Input(UpdateMode.Daily, At(30, 13, 20), state: RootState.Unavailable, lastAttempt: At(31, 13, 1)), now: At(31, 13, 2)));
            // Another time of day.
            Check.Equal(At(31, 7, 30).AddDays(1), Next(Input(UpdateMode.Daily, At(31, 7, 45), time: "07:30")));
        });

        runner.Test("times of day across the change to and from summer time", () =>
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Rome", out var rome)) throw new SkipException("no time zone data on this machine");
            var time = new TimeOnly(2, 30);
            // 28 March 2027: 02:30 does not exist; the scan runs at 03:30 local, 01:30 UTC.
            Check.Equal(new DateTime(2027, 3, 28, 1, 30, 0, DateTimeKind.Utc), UpdateSchedule.NextOccurrence(time, rome, new DateTime(2027, 3, 27, 12, 0, 0, DateTimeKind.Utc)));
            // 31 October 2027: 02:30 comes twice; one scan, and the next is a day later.
            var first = UpdateSchedule.NextOccurrence(time, rome, new DateTime(2027, 10, 30, 12, 0, 0, DateTimeKind.Utc));
            var second = UpdateSchedule.NextOccurrence(time, rome, first);
            Check.True(second - first >= TimeSpan.FromHours(23), $"{first:u} then {second:u}");
            Check.True(UpdateSchedule.LastOccurrence(time, rome, first.AddMinutes(1)) == first, "last occurrence is the one just passed");
        });

        runner.Test("only on request: never by itself once the first indexing is done", () =>
        {
            var ended = Noon.AddDays(-30);
            Check.True(Next(Input(UpdateMode.Manual, ended, atStart: true)) is null, "not at program start");
            Check.True(Next(Input(UpdateMode.Manual, ended, wanted: true, lastAttempt: ended)) is null, "not for notifications");
            Check.True(Next(Input(UpdateMode.Manual, ended, state: RootState.Unavailable, lastAttempt: ended)) is null, "not to try again");
        });

        runner.Test("after a failure the next attempt has a time, and the waits grow", () =>
        {
            var ended = Noon.AddSeconds(-10);
            Check.Equal(ended + 1 * Minute, Next(Input(UpdateMode.Automatic, null, state: RootState.Failed, lastAttempt: ended, failures: 1)));
            Check.Equal(ended + 4 * Minute, Next(Input(UpdateMode.Automatic, Noon.AddDays(-1), state: RootState.Failed, lastAttempt: ended, failures: 3)));
            Check.Equal(ended + 60 * Minute, Next(Input(UpdateMode.Daily, Noon.AddDays(-1), state: RootState.Failed, lastAttempt: ended, failures: 30)), "at most an hour");
            // Rule 3 kept the previous index: the scan that can confirm comes as in automatic mode, also for a daily archive.
            Check.Equal(ended + 5 * Minute, Next(Input(UpdateMode.Daily, Noon.AddDays(-1), state: RootState.DropNotConfirmed, lastAttempt: ended)));
        });

        runner.Group("Update modes: the service");

        runner.Test("searching reads the first folders found again, so a new file shows up without notifications", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitIdle(catalog);
            int scans = world.Scans;

            // Arrived from another PC: no notification here.
            world.Archive.Add("Rossi/Contratti/Arrivato ora.pdf", "Rossi/Fatture/2024/Altra nota.pdf");
            world.Archive.ClearCalls();
            var rows = ResultBuilder.Search(catalog.Current, "rossi", 50).Items;
            Check.Equal("Rossi", rows[0].Name);
            service.RequestFreshen(ResultRefresh.FoldersToFreshen(rows));
            WaitUntil(() => Found(catalog, "arrivato") == 1 && Found(catalog, "altra") == 1, "the folder found and the folders inside it were read again");
            Check.Equal(scans, world.Scans, "without a complete scan");
            Check.True(world.Archive.Calls <= 6, $"{world.Archive.Calls} folders read: the ones under the result, not the archive");
            Check.Equal(0, world.Archive.CallsFor("Verdi"));

            // The results change, the window searches again and asks again: nothing is read twice in a row.
            int calls = world.Archive.Calls;
            service.RequestFreshen(ResultRefresh.FoldersToFreshen(ResultBuilder.Search(catalog.Current, "rossi", 50).Items));
            Thread.Sleep(300);
            Check.Equal(calls, world.Archive.Calls, "the same folders are not read again at once");
        });

        runner.Test("only on request: nothing is read by itself, F5 reads everything", () =>
        {
            using var world = new World(UpdateMode.Manual);
            world.Options.MinScanInterval = TimeSpan.FromMilliseconds(50);
            var catalog = world.NewCatalog();
            using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitIdle(catalog);        // the first indexing happens in every mode
            Check.Equal(1, Found(catalog, "piano"));
            world.Archive.ClearCalls();

            world.Archive.Add("Verdi/nuovo.pdf");
            service.ReportChange("a", world.Archive.PathOf("Verdi/nuovo.pdf"));
            service.ReportChange("a", null);
            service.RequestFreshen([world.Archive.PathOf("Verdi")]);
            Thread.Sleep(500);
            Check.Equal(0, world.Archive.Calls, "no notification, no search, no interval makes it read");
            var status = service.GetStatuses()[0];
            Check.True(status.NextCheckUtc is null && status.Mode == UpdateMode.Manual, "no next check");

            service.RefreshNow();
            WaitUntil(() => Found(catalog, "nuovo") == 1, "refresh on request");

            // Changed to automatic while running: nothing restarts, and from now on changes are followed.
            int scans = world.Scans;
            service.SetSchedule("a", UpdateMode.Automatic, new TimeOnly(13, 0));
            world.Options.MinScanInterval = TimeSpan.FromHours(1);
            world.Archive.Add("Verdi/seguito.pdf");
            service.ReportChange("a", world.Archive.PathOf("Verdi/seguito.pdf"));
            WaitUntil(() => Found(catalog, "seguito") == 1, "followed after the change of mode");
            Check.True(service.GetStatuses()[0].NextCheckUtc is not null, "and the next check has a time");
            Check.True(world.Scans <= scans + 1, "at most the periodic scan that was already due");
        });

        runner.Test("nobody looking: changes are only collected, and read at once when the window opens", () =>
        {
            using var world = new World();
            world.Options.RestingDelay = TimeSpan.FromHours(1);
            var catalog = world.NewCatalog();
            using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
            service.Start();
            WaitIdle(catalog);
            world.Archive.ClearCalls();

            world.Archive.Add("Verdi/intanto.pdf", "Bianchi/Contratti/altro.pdf");
            service.ReportChange("a", world.Archive.PathOf("Verdi/intanto.pdf"));
            service.ReportChange("a", world.Archive.PathOf("Bianchi/Contratti/altro.pdf"));
            Thread.Sleep(400);
            Check.Equal(0, world.Archive.Calls, "nothing is read while the window is closed");
            Check.Equal(0, Found(catalog, "intanto"));
            var status = service.GetStatuses()[0];
            Check.True(status.Resting && status.FoldersWaiting == 2, $"resting, with {status.FoldersWaiting} folders waiting");

            var watch = System.Diagnostics.Stopwatch.StartNew();
            service.SetAttention(true);
            Check.True(watch.ElapsedMilliseconds < 50, "opening the window does not wait for the reading");
            WaitUntil(() => Found(catalog, "intanto") == 1 && Found(catalog, "altro") == 1, "read when the window opens");
            Check.Equal(2, world.Archive.Calls, "the two folders, nothing else");
            Check.True(!service.GetStatuses()[0].Resting, "no longer resting");

            // Closed again: back to collecting.
            service.SetAttention(false);
            world.Archive.Add("Verdi/dopo.pdf");
            service.ReportChange("a", world.Archive.PathOf("Verdi/dopo.pdf"));
            Thread.Sleep(300);
            Check.Equal(0, Found(catalog, "dopo"));
        });

        runner.Test("nobody looking: what was collected is read after a while, all together", () =>
        {
            using var world = new World();
            world.Options.RestingDelay = TimeSpan.FromMilliseconds(600);
            var catalog = world.NewCatalog();
            using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
            service.Start();
            WaitIdle(catalog);
            world.Archive.ClearCalls();
            for (int i = 0; i < 20; i++)
            {
                world.Archive.Add($"Verdi/arrivo {i}.pdf");
                service.ReportChange("a", world.Archive.PathOf($"Verdi/arrivo {i}.pdf"));
                Thread.Sleep(10);
            }
            Check.Equal(0, world.Archive.Calls, "not yet");
            WaitUntil(() => Found(catalog, "arrivo") == 20, "read after the resting delay");
            Check.Equal(1, world.Archive.Calls, "twenty changes in one folder: one reading");
            Check.Equal(1, service.GetStatuses()[0].FolderUpdates, "one update");
        });

        runner.Test("a renamed folder is read again under its old name too, when something is there again", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
            service.Start();
            service.SetAttention(true);
            WaitIdle(catalog);
            Check.Equal(1, Found(catalog, "contratto"));

            // "Rossi" is renamed, and a new empty "Rossi" is made before the folders are read: the same name, another folder.
            world.Archive.Move("Rossi", "Rossi vecchio");
            world.Archive.Add("Rossi/");
            service.ReportRename("a", world.Archive.PathOf("Rossi"), world.Archive.PathOf("Rossi vecchio"));
            service.ReportChange("a", world.Archive.PathOf("Rossi"));
            WaitUntil(() => ResultBuilder.Search(catalog.Current, "contratto", 5).Items is [{ } row] && row.FullPath.Contains("vecchio", StringComparison.Ordinal),
                "what was inside is now found in the renamed folder only");
            Check.Sequence(world.Archive.ExpectedOrder(), MemoryArchive.Paths(catalog.ToSnapshot("a")!), "same list as a complete scan");
        });

        runner.Test("a folder removed and replaced by another with the same name is read to the bottom; a removed file is not", () =>
        {
            using var world = new World();
            world.Archive.Add("Rossi/Contratti/2024/vecchio.pdf", "Rossi/Fatture/2024/altra.pdf");
            // Enough around it that what goes is well under the 30% of rule 3.
            for (int i = 0; i < 30; i++) world.Archive.Add($"Verdi/Lavori/foto {i}.jpg");
            var catalog = world.NewCatalog();
            using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
            service.Start();
            service.SetAttention(true);
            WaitIdle(catalog);
            Check.Equal(1, Found(catalog, "vecchio"));

            // "Rossi" is moved out of the archive, and another folder arrives with the same name and the same
            // folders inside, but other files. Windows reports the removal and the arrival, nothing from inside.
            world.Archive.Remove("Rossi");
            world.Archive.Add("Rossi/Contratti/2024/nuovo.pdf", "Rossi/Fatture/");
            world.Archive.ClearCalls();
            service.ReportRemoved("a", world.Archive.PathOf("Rossi"));
            service.ReportChange("a", world.Archive.PathOf("Rossi"));
            WaitUntil(() => Found(catalog, "nuovo") == 1, "the new content is found");
            Check.Equal(0, Found(catalog, "vecchio") + Found(catalog, "contratto") + Found(catalog, "nota"), "nothing of the old folder stays");
            Check.Sequence(world.Archive.ExpectedOrder(), MemoryArchive.Paths(catalog.ToSnapshot("a")!), "same list as a complete scan");

            // A removed file: its folder is read, and nothing below it.
            world.Archive.Remove("Rossi/Contratti/2024/nuovo.pdf");
            world.Archive.ClearCalls();
            int updates = service.GetStatuses()[0].FolderUpdates;
            service.ReportRemoved("a", world.Archive.PathOf("Rossi/Contratti/2024/nuovo.pdf"));
            WaitUntil(() => service.GetStatuses()[0].FolderUpdates > updates && Found(catalog, "nuovo") == 0, "the file is gone from the index");
            Check.Sequence([world.Archive.PathOf("Rossi/Contratti/2024")], world.Archive.Read, "one folder read");
        });

        runner.Test("trusted notifications make complete scans rare; anything lost brings one within the budget; diagnostics say why", () =>
        {
            using var world = new World();
            world.Options.UseWatchers = true;
            world.Options.MinScanInterval = TimeSpan.FromMinutes(5);
            // A real folder, so that notifications can be asked for; what kind of drive it is on is made up.
            Directory.CreateDirectory(Path.Combine(world.Temp.Root, "vero", "Rossi"));
            File.WriteAllText(Path.Combine(world.Temp.Root, "vero", "Rossi", "a.txt"), "");
            var root = new RootConfig { Id = "a", Label = "Archivio", Path = Path.Combine(world.Temp.Root, "vero") };
            foreach (var (volume, trusted) in new[] { (new VolumeFacts("Fixed", "NTFS"), true), (new VolumeFacts("Fixed", "exFAT"), false), ((VolumeFacts?)null, false) })
            {
                var lister = new OnDrive(volume);
                var catalog = new Catalog([root], Path.Combine(world.Temp.Root, "dati" + (volume?.Format ?? "none")), NameFilter.None, lister, null, null,
                    new CatalogOptions { Walk = new WalkOptions { Tick = TimeSpan.FromMilliseconds(10) } });
                using var service = new IndexService(catalog, [root], NameFilter.None, world.Options);
                service.Start();
                WaitIdle(catalog);
                WaitUntil(() => service.GetStatuses()[0].Notifications == "on", "notifications on");
                var status = service.GetStatuses()[0];
                Check.Equal(trusted, status.NotificationsTrusted, $"{volume}: trusted");
                var next = status.NextCheckUtc!.Value - DateTime.UtcNow;
                if (trusted) Check.True(next > TimeSpan.FromHours(5.9) && next <= TimeSpan.FromHours(6), $"next complete scan in six hours: {next}");
                else Check.True(next > TimeSpan.FromMinutes(4) && next <= TimeSpan.FromMinutes(5), $"next complete scan as in 0.1.1: {next}");
                string text = DiagnosticsReport.Build([status], DateTime.UtcNow, DateTime.UtcNow.AddMinutes(-1));
                Check.True(text.Contains(trusted ? "complete scans: rare, as a safety check, every 6 hours or more; change notifications relied on: yes (fixed drive, NTFS)"
                    : volume is null ? "within about 5% of the time; change notifications relied on: no (the kind of drive is not known yet)"
                    : "within about 5% of the time; change notifications relied on: no (fixed drive, exFAT)", StringComparison.Ordinal), text);
                Check.True(!text.Contains("vero", StringComparison.Ordinal) && !text.Contains("Rossi", StringComparison.Ordinal), "no names in the diagnostics");
                Check.True(StatusText.Freshness(status, DateTime.UtcNow).Length > 0, "Settings still say when the next check is");
                if (!trusted) continue;

                // Notifications were lost: no longer trusted, and the scan comes within the budget instead of in six hours.
                int scans = catalog.GetStatus("a").FolderUpdates;
                service.ReportChange("a", null);
                WaitUntil(() => service.GetStatuses()[0] is { NotificationsTrusted: false } or { NextCheckUtc: null }
                    || service.GetStatuses()[0].NextCheckUtc - DateTime.UtcNow < TimeSpan.FromMinutes(6), "a complete scan is due soon");
                var after = service.GetStatuses()[0];
                Check.True(after.NextCheckUtc is null || after.NextCheckUtc.Value - DateTime.UtcNow < TimeSpan.FromMinutes(6), "within the budget, not in six hours");
            }
        });

        runner.Test("what changes inside a folder that is left out makes nothing happen", () =>
        {
            using var world = new World();
            world.Archive.Add("Sistema/Temp/a.tmp.pdf", "Sistema/altro/b.pdf", "node_modules/x/y.js");
            world.Root.ExcludeFolders = ["Sistema\\Temp", "*\\cache"];
            var names = new NameFilter(["node_modules"]);
            var catalog = new Catalog([world.Root], world.Temp.Root, names, world.Archive, null, null, new CatalogOptions { Walk = new WalkOptions { Tick = TimeSpan.FromMilliseconds(10) } });
            using var service = new IndexService(catalog, [world.Root], names, world.Options);
            service.Start();
            service.SetAttention(true);
            WaitIdle(catalog);
            Check.Equal(0, Found(catalog, "tmp"), "the folder left out was not indexed");
            Check.Equal(1, Found(catalog, "altro"));
            world.Archive.ClearCalls();

            world.Archive.Add("Sistema/Temp/nuovo.pdf", "Sistema/Temp/giu/in fondo.pdf", "Rossi/cache/z.pdf", "node_modules/x/altro.js");
            service.ReportChange("a", world.Archive.PathOf("Sistema/Temp/nuovo.pdf"));
            service.ReportChange("a", world.Archive.PathOf("Sistema/Temp/giu/in fondo.pdf"));
            service.ReportChange("a", world.Archive.PathOf("Rossi/cache/z.pdf"));
            service.ReportChange("a", world.Archive.PathOf("node_modules/x/altro.js"));
            Thread.Sleep(400);
            Check.Equal(0, world.Archive.Calls, "no folder is read for them");
            Check.Equal(0, service.GetStatuses()[0].FoldersWaiting, "and none waits");

            // The folder that contains a folder left out is read as usual, and still leaves it out.
            world.Archive.Add("Rossi/vero.pdf");
            service.ReportChange("a", world.Archive.PathOf("Rossi/vero.pdf"));
            WaitUntil(() => Found(catalog, "vero") == 1, "a change next to it is followed");
            Check.Equal(0, Found(catalog, "cache"), "the folder left out stays out");
        });

        runner.Test("after a change of settings an archive that is the same is not scanned again", () =>
        {
            using var world = new World();
            var first = world.NewCatalog();
            using (var service = new IndexService(first, [world.Root], NameFilter.None, world.Options))
            {
                service.Start();
                service.SetAttention(true);     // as with the search window open
                WaitIdle(first);
            }
            world.Archive.ClearCalls();
            // As after OK in Settings: a new catalog from the saved files, a new service that is not "at program start".
            var second = world.NewCatalog();
            second.LoadSaved();
            using var again = new IndexService(second, [world.Root], NameFilter.None, world.Options, atProgramStart: false);
            again.Start();
            again.SetAttention(true);     // as with the search window open
            Thread.Sleep(400);
            Check.Equal(0, world.Archive.Calls, "nothing was read");
            Check.Equal(1, Found(second, "piano"));
            var status = again.GetStatuses()[0];
            Check.True(status.NextCheckUtc > DateTime.UtcNow.AddMinutes(50), "the next scan is an interval after the last one");
            Check.True(status.LastScanDuration is not null, "the duration of the last scan is remembered across restarts");
        });

        runner.Test("at program start an automatic archive is scanned, a daily one only if its scan was missed", () =>
        {
            foreach (var mode in new[] { UpdateMode.Automatic, UpdateMode.Daily })
            {
                using var world = new World(mode);
                world.NewCatalog().Scan("a");
                world.Archive.Add("Verdi/intanto.pdf");
                // The daily time is an hour from now: today's scan is not due yet... unless the last one is older than a day.
                world.Root.UpdateTime = DateTime.Now.AddHours(1).ToString("HH:mm");
                var catalog = world.NewCatalog();
                catalog.LoadSaved();
                using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
                service.Start();
                service.SetAttention(true);     // as with the search window open
                if (mode == UpdateMode.Automatic)
                {
                    WaitUntil(() => Found(catalog, "intanto") == 1, "scanned at start");
                    continue;
                }
                Thread.Sleep(400);
                // Around midnight "an hour from now" is tomorrow and yesterday's occurrence was missed: then a scan is right.
                if (DateTime.Now.Hour < 23) Check.Equal(0, Found(catalog, "intanto"), "daily: not scanned at start");
            }
        });

        runner.Group("Update modes: texts");

        runner.Test("progress of the first indexing, with a clear message when nothing moves", () =>
        {
            UiText.SetLanguage("en");
            var status = new RootStatus("a", "Clients", RootState.NotScannedYet, 48000, null, null, 0, true)
            {
                ScanEntries = 48000,
                ScanElapsed = TimeSpan.FromMinutes(12.4),
                LastProgressUtc = Noon.AddSeconds(-5),
            };
            Check.Equal("Clients: first indexing, 48,000 items so far, 12 min", StatusText.Summary([status], Noon));
            Check.Equal("Clients: first indexing, 48,000 items so far, 12 min, nothing new for 3 min",
                StatusText.Summary([status with { LastProgressUtc = Noon.AddMinutes(-3.5) }], Noon));
            Check.Equal("Clients: first indexing, 0 items so far, less than a minute",
                StatusText.Summary([status with { ScanEntries = 0, ScanElapsed = TimeSpan.FromSeconds(3) }], Noon));
            Check.Equal("Clients: not reachable. The first indexing continues when it is back (48,000 items so far)",
                StatusText.Summary([status with { IsScanning = false, State = RootState.Unavailable }], Noon));
            UiText.SetLanguage("it");
            Check.Equal("Clients: prima indicizzazione, 48.000 elementi finora, 12 min, nessuna novità da 3 min",
                StatusText.Summary([status with { LastProgressUtc = Noon.AddMinutes(-3.5) }], Noon));
            UiText.SetLanguage("en");
            // A routine check of an archive that is already indexed is not worth a line.
            Check.Equal("", StatusText.Summary([status with { State = RootState.UpToDate, HasCompleteIndex = true, IndexTimeUtc = Noon }], Noon));
        });

        runner.Test("how fresh an archive is and when it is checked next", () =>
        {
            UiText.SetLanguage("en");
            var status = new RootStatus("a", "Clients", RootState.UpToDate, 100, Noon.AddMinutes(-12), TimeSpan.FromSeconds(3), 0, false)
            {
                HasCompleteIndex = true,
                NextCheckUtc = Noon.AddMinutes(150),
            };
            Check.Equal("Updated 12 min ago, next check at 14:30", StatusText.Freshness(status, Noon, Zone));
            Check.Equal("Updated 12 min ago, next check tomorrow at 13:00", StatusText.Freshness(status with { NextCheckUtc = Noon.AddHours(25) }, Noon, Zone));
            Check.Equal("Updated 12 min ago, next check on 3 Jan at 07:05", StatusText.Freshness(status with { NextCheckUtc = new DateTime(2027, 1, 3, 6, 5, 0, DateTimeKind.Utc) }, Noon, Zone));
            Check.Equal("Updated 12 min ago, next check now", StatusText.Freshness(status with { NextCheckUtc = Noon.AddMinutes(-1) }, Noon, Zone));
            Check.Equal("Updated 12 min ago, no automatic checks: press F5 or Refresh now",
                StatusText.Freshness(status with { NextCheckUtc = null, Mode = UpdateMode.Manual }, Noon, Zone));
            Check.Equal("Updated 12 min ago, check in progress (4,000 items, 2 min)",
                StatusText.Freshness(status with { IsScanning = true, ScanEntries = 4000, ScanElapsed = TimeSpan.FromMinutes(2) }, Noon, Zone));
            var indexing = new RootStatus("a", "Clients", RootState.NotScannedYet, 10, null, null, 0, true) { ScanEntries = 10 };
            Check.Equal("First indexing in progress: 10 items so far, less than a minute", StatusText.Freshness(indexing, Noon, Zone));
            Check.Equal("not reachable", StatusText.Freshness(indexing with { IsScanning = false, EntryCount = 0, State = RootState.Unavailable }, Noon, Zone));
            UiText.SetLanguage("it");
            Check.Equal("Aggiornato 12 min fa, prossimo controllo alle 14:30", StatusText.Freshness(status, Noon, Zone));
            Check.Equal("Aggiornato 12 min fa, prossimo controllo domani alle 13:00", StatusText.Freshness(status with { NextCheckUtc = Noon.AddHours(25) }, Noon, Zone));
            UiText.SetLanguage("en");

            foreach (var mode in Enum.GetValues<UpdateMode>())
                foreach (var language in new[] { "en", "it" })
                {
                    UiText.SetLanguage(language);
                    Check.True(!StatusText.ModeName(mode).StartsWith("Mode.", StringComparison.Ordinal), $"{mode} has a name in {language}");
                    string help = StatusText.ModeHelp(mode);
                    Check.True(!help.StartsWith("Mode.", StringComparison.Ordinal) && help.Length is > 30 and < 170 && !help.Contains('\n'), $"{mode}: one plain line in {language}");
                }
            UiText.SetLanguage("en");
        });

        runner.Test("diagnostics: figures and states, no name of archive, folder or file", () =>
        {
            using var world = new World();
            world.Archive.Failures[world.Archive.PathOf("Rossi/Fatture")] = () => new IOException("Fatture unreachable");
            var catalog = world.NewCatalog();
            using var service = new IndexService(catalog, [world.Root], NameFilter.None, world.Options);
            service.Start();
            service.SetAttention(true);     // as with the search window open
            WaitIdle(catalog);
            List<string> log;
            lock (world.Log) log = [.. world.Log];
            var statuses = service.GetStatuses();
            var now = DateTime.UtcNow;
            string text = DiagnosticsReport.Build(statuses, now, now.AddHours(-3), log);
            foreach (string word in new[] { "Archivio", "Rossi", "Fatture", "Bianchi", "piano", world.Archive.Root, world.Temp.Root })
                Check.True(!text.Contains(word, StringComparison.OrdinalIgnoreCase), $"the text to send contains '{word}'");
            foreach (string expected in new[]
                     {
                         "FolderLeap " + AppInfo.Version, "Archives: 1", "Archive 1", "update: automatic", "state: up to date", "index: complete, 8 entries",
                         "folders not read: error 1, no answer 0", "errors: IOException x2", "calls that have not returned: 0 of at most 3",
                         "change notifications: off", "next complete scan: ", "Log, last", "archive 1: scan Updated", "running for 3 h 0 min",
                     })
                Check.True(text.Contains(expected, StringComparison.Ordinal), $"missing '{expected}' in:\n{text}");
            Check.True(DiagnosticsReport.Build(statuses, DateTime.UtcNow, DateTime.UtcNow, null, includeLabels: true).Contains("Archive 1: Archivio"),
                "on the user's own screen the name can be shown");
            Check.True(DiagnosticsReport.Build([], DateTime.UtcNow, DateTime.UtcNow).Contains("Archives: 0"), "no archives");
        });

        runner.Test("diagnostics: archive ids written in the log by version 0.1.0 are taken out", () =>
        {
            string[] old =
            [
                "2026-12-31 09:40:12 root studio-rossi: loaded saved index, 12 entries",
                "2026-12-31 09:41:12 root studio-rossi: scan failed, IOException",
                "2026-12-31 09:42:12 root bianchi_2: no change notifications, ArgumentException",
                "2026-12-31 09:43:12 archive 1: scan Updated, 12 entries",
            ];
            string text = DiagnosticsReport.Build([], DateTime.UtcNow, DateTime.UtcNow, old);
            foreach (string word in new[] { "rossi", "bianchi" })
                Check.True(!text.Contains(word, StringComparison.OrdinalIgnoreCase), $"the text to send contains '{word}'");
            foreach (string expected in new[] { "loaded saved index, 12 entries", "scan failed, IOException", "no change notifications, ArgumentException", "archive 1: scan Updated" })
                Check.True(text.Contains(expected, StringComparison.Ordinal), $"missing '{expected}' in:\n{text}");
        });

        runner.Test("results that refresh by themselves never move the selected row or the rows above it", () =>
        {
            static ResultItem Row(string name, bool dir = false) => new(name, "/x/" + name, dir, [name]);
            var shown = new[] { Row("a"), Row("b"), Row("c"), Row("d") };
            var fresh = new[] { Row("new"), Row("c"), Row("a"), Row("e") };          // b and d are gone, new and e arrived

            Check.Sequence(["new", "c", "a", "e"], ResultRefresh.Merge(shown, fresh, 0, 50).Select(r => r.Name), "nothing selected: the fresh list");
            Check.Sequence(["a", "new", "c", "e"], ResultRefresh.Merge(shown, fresh, 1, 50).Select(r => r.Name), "first row selected: it stays first");
            Check.Sequence(["a", "b", "c", "new", "e"], ResultRefresh.Merge(shown, fresh, 3, 50).Select(r => r.Name), "third row selected: three rows stay");
            Check.Sequence(["a", "b", "new"], ResultRefresh.Merge(shown, fresh, 2, 3).Select(r => r.Name), "the limit is respected");
            Check.True(ReferenceEquals(shown, ResultRefresh.Merge(shown, [Row("a"), Row("b"), Row("c"), Row("d")], 1, 50)), "nothing changed: same list, nothing to redraw");
            Check.True(!ReferenceEquals(shown, ResultRefresh.Merge(shown, [Row("a"), Row("b"), Row("c"), Row("d", dir: true)], 1, 50)), "a file that became a folder is a change");
            Check.Sequence(["a"], ResultRefresh.Merge([], [Row("a")], 5, 50).Select(r => r.Name), "nothing shown yet");

            var random = new Random(9);
            for (int round = 0; round < 2000; round++)
            {
                var before = Enumerable.Range(0, random.Next(0, 12)).Select(_ => random.Next(15)).Distinct().Select(i => Row("r" + i)).ToArray();
                var after = Enumerable.Range(0, random.Next(0, 12)).Select(_ => random.Next(15)).Distinct().Select(i => Row("r" + i)).ToArray();
                int frozen = random.Next(0, before.Length + 2), max = random.Next(1, 12);
                var merged = ResultRefresh.Merge(before, after, frozen, max);
                int kept = Math.Min(frozen, before.Length);
                Check.Sequence(before.Take(kept).Select(r => r.Name), merged.Take(kept).Select(r => r.Name), "frozen rows stay where they are");
                Check.Equal(merged.Count, merged.Select(r => r.FullPath).Distinct().Count(), "no row twice");
                var rest = merged.Skip(kept).Select(r => r.Name).ToList();
                var frozenNames = before.Take(kept).Select(r => r.Name).ToHashSet();
                Check.Sequence(after.Select(r => r.Name).Where(n => !frozenNames.Contains(n)).Take(rest.Count), rest, "below them, the fresh results in their order");
                Check.True(merged.Count <= Math.Max(max, kept), "never more rows than the limit, unless they were there and selected");
            }
        });

        runner.Test("which folders to read again for a search", () =>
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            ResultItem Row(string path, bool dir) => new(Path.GetFileName(path), path.Replace("/", sep), dir, []);
            var rows = new[] { Row("/a/Rossi", true), Row("/a/Rossi/x.pdf", false), Row("/a/Bianchi/y.pdf", false), Row("/a/Verdi", true), Row("/a/Neri", true) };
            Check.Sequence(new[] { "/a/Rossi", "/a/Bianchi", "/a/Verdi" }.Select(p => p.Replace("/", sep)), ResultRefresh.FoldersToFreshen(rows),
                "first three folders: a folder itself, for a file the folder it is in, no repetitions");
            Check.Equal(0, ResultRefresh.FoldersToFreshen([]).Count);
        });

        runner.Group("Update modes: configuration");

        runner.Test("a configuration of version 0.1.0 loads, with every archive on automatic", () =>
        {
            var config = AppConfig.Parse("""
                { "roots": [ { "id": "clienti", "label": "Clienti", "path": "G:\\Clienti", "kind": "cloud" } ],
                  "hotkey": "Ctrl+Shift+Space", "language": "auto", "minScanIntervalMinutes": 5, "prefetchMaxMB": 20 }
                """);
            Check.Equal(UpdateMode.Automatic, config.Roots[0].Mode);
            Check.Equal(new TimeOnly(13, 0), config.Roots[0].DailyTime);
            Check.Equal(30, config.FolderTimeoutSeconds);
            Check.Equal(0, config.Validate().Count(p => !p.StartsWith("root.path", StringComparison.Ordinal)));     // the path is a Windows one
            Check.True(config.ToJson().Contains("\"update\": \"automatic\""), "written from now on");
        });

        runner.Test("update mode and time are saved; unknown values and keys do no harm", () =>
        {
            var config = AppConfig.Parse("""
                { "roots": [
                    { "id": "a", "label": "A", "path": "C:\\A", "update": "daily", "updateTime": "07:30", "futureSetting": { "x": 1 } },
                    { "id": "b", "label": "B", "path": "C:\\B", "update": "Manual" },
                    { "id": "c", "label": "C", "path": "C:\\C", "update": "every-hour", "updateTime": "25:99" },
                    { "id": "d", "label": "D", "path": "C:\\D", "update": null } ] }
                """);
            Check.Equal(UpdateMode.Daily, config.Roots[0].Mode);
            Check.Equal(new TimeOnly(7, 30), config.Roots[0].DailyTime);
            Check.Equal(UpdateMode.Manual, config.Roots[1].Mode);
            Check.Equal(UpdateMode.Automatic, config.Roots[2].Mode, "a mode this version does not know counts as automatic");
            Check.Equal(UpdateMode.Automatic, config.Roots[3].Mode);
            Check.Equal(0, config.Validate().Count(p => p.StartsWith("root.updateTime", StringComparison.Ordinal)), "a wrong time matters only for a daily archive");

            config.Roots[2].Mode = UpdateMode.Daily;
            Check.Sequence(["root.updateTime.invalid:c"], config.Validate().Where(p => p.StartsWith("root.updateTime", StringComparison.Ordinal)));
            config.Roots[2].UpdateTime = "9:05";
            Check.Equal(new TimeOnly(9, 5), config.Roots[2].DailyTime);
            config.Roots[1].Mode = UpdateMode.Frequent;
            string json = config.ToJson();
            var again = AppConfig.Parse(json);
            Check.Equal(UpdateMode.Frequent, again.Roots[1].Mode);
            Check.Equal("07:30", again.Roots[0].UpdateTime);
            Check.True(json.Contains("\"futureSetting\""), "a setting of an archive that this version does not know survives a save");
        });

        runner.Test("OK in Settings: what has to restart and what does not", () =>
        {
            AppConfig Make() => AppConfig.Parse("""
                { "roots": [ { "id": "a", "label": "A", "path": "C:\\A" }, { "id": "b", "label": "B", "path": "C:\\B" } ] }
                """);
            var before = Make();
            var same = Make();
            same.Hotkey = "Ctrl+Shift+K";
            same.Language = "it";
            same.Roots[0].Kind = RootKind.Cloud;
            var changes = ConfigChanges.Compare(before, same);
            Check.True(!changes.RestartIndexing && !changes.ScheduleChanged, "shortcut, language, kind: indexing is not touched");
            Check.Sequence(["a", "b"], changes.UnchangedRootIds.Order());

            var mode = Make();
            mode.Roots[1].Mode = UpdateMode.Daily;
            changes = ConfigChanges.Compare(before, mode);
            Check.True(!changes.RestartIndexing && changes.ScheduleChanged, "a mode: applied without restarting");
            mode.Roots[1].UpdateTime = "08:00";
            Check.True(ConfigChanges.Compare(Make(), mode).ScheduleChanged && ConfigChanges.Compare(mode, mode).ScheduleChanged == false, "a time");

            var added = Make();
            added.Roots.Add(new RootConfig { Id = "c", Label = "C", Path = @"C:\C" });
            changes = ConfigChanges.Compare(before, added);
            Check.True(changes.RestartIndexing, "a new archive");
            Check.Sequence(["a", "b"], changes.UnchangedRootIds.Order(), "the others go on from what they have");

            var moved = Make();
            moved.Roots[0].Path = @"C:\Altrove";
            changes = ConfigChanges.Compare(before, moved);
            Check.True(changes.RestartIndexing, "another folder");
            Check.Sequence(["b"], changes.UnchangedRootIds);

            var renamed = Make();
            renamed.Roots[0].Label = "Altro nome";
            changes = ConfigChanges.Compare(before, renamed);
            Check.True(changes.RestartIndexing && changes.UnchangedRootIds.Count == 2, "a new name: the index is put together again, nothing is scanned");

            var removed = Make();
            removed.Roots.RemoveAt(0);
            Check.True(ConfigChanges.Compare(before, removed).RestartIndexing, "one archive less");

            var excluded = Make();
            excluded.ExcludeNames.Add("*.bak");
            changes = ConfigChanges.Compare(before, excluded);
            Check.True(changes.RestartIndexing && changes.UnchangedRootIds.Count == 0, "other exclusions: everything is read again");
        });
    }
}
