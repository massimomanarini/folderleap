namespace FolderLeap.Core.Tests;

/// <summary>Folders left out of an archive, what is proposed for a system disk, rule 3 when exclusions change, the changes file.</summary>
public static class ExclusionTests
{
    sealed class World : IDisposable
    {
        public readonly TempFolder Temp = new();
        public readonly MemoryArchive Archive = new(
            "Windows/Temp/a.txt", "Windows/Temp/giu/b.txt", "Windows/System32/c.dll", "Users/anna/AppData/Local/Temp/d.txt",
            "Users/anna/AppData/Roaming/e.txt", "Users/anna/Documenti/Rossi/Contratto.pdf", "Users/luca/AppData/Local/f.txt",
            "Users/luca/Documenti/Bianchi/Nota.pdf", "Dati/Temp/g.txt", "Dati/h.tmp");
        public readonly RootConfig Root;
        public readonly List<string> Log = [];
        public readonly NameFilter Names = new(["*.tmp"]);
        public readonly CatalogOptions Options = new() { SaveDelay = TimeSpan.FromHours(1), Walk = new WalkOptions { Tick = TimeSpan.FromMilliseconds(10) } };

        public World()
        {
            Root = new RootConfig { Id = "c", Label = "Disco", Path = Archive.Root };
        }

        public Catalog NewCatalog() => new([Root], Temp.Root, Names, Archive, null, m => { lock (Log) Log.Add(m); }, Options);

        public void Dispose() => Temp.Dispose();
    }

    static List<string> Paths(Catalog catalog) => MemoryArchive.Paths(catalog.ToSnapshot("c")!);

    static int Found(Catalog catalog, string query) => catalog.Current.Search(query, 50).Count;

    public static void Register(TestRunner runner)
    {
        runner.Group("Exclusions: folders left out of an archive");

        runner.Test("a folder is left out by its path, with * for any name; the same name elsewhere stays", () =>
        {
            using var world = new World();
            world.Root.ExcludeFolders = ["Windows\\Temp", "Users/*/AppData/Local"];
            var catalog = world.NewCatalog();
            catalog.Scan("c");
            var paths = Paths(catalog);
            Check.True(!paths.Any(p => p.StartsWith("Windows/Temp", StringComparison.Ordinal)), "Windows/Temp is left out, with what it contains");
            Check.True(!paths.Any(p => p.Contains("AppData/Local", StringComparison.Ordinal)), "for every user");
            Check.True(paths.Contains("Windows/System32/c.dll") && paths.Contains("Users/anna/AppData/Roaming/e.txt"), "what is next to it stays");
            Check.True(paths.Contains("Dati/Temp/g.txt"), "a folder with the same name in another place stays");
            Check.True(!paths.Contains("Dati/h.tmp"), "names left out everywhere still are");
            Check.Equal(0, world.Archive.CallsFor("Windows/Temp") + world.Archive.CallsFor("Users/anna/AppData/Local"), "a folder left out is not read");

            world.Archive.Add("Windows/Temp/nuovo.txt", "Windows/nuovo qui.txt");
            catalog.UpdateFolders("c", [world.Archive.PathOf("Windows")]);
            Check.Equal(1, Found(catalog, "nuovo"), "also when its folder is read again");
        });

        runner.Test("rule 3: entries that go because of a new exclusion are not a suspicious drop; a real drop still is", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("c");
            int before = catalog.GetStatus("c").EntryCount;
            catalog.Flush();

            // The user leaves out most of the archive and the program starts again.
            world.Root.ExcludeFolders = ["Windows", "Users\\*\\AppData"];
            catalog = world.NewCatalog();
            catalog.LoadSaved();
            int after = catalog.GetStatus("c").EntryCount;
            Check.True(after * 100 < before * 70, $"more than 30% is left out: {before} -> {after}");
            Check.Equal(0, Found(catalog, "system32"), "what is left out is gone at once, before any scan");
            Check.True(catalog.TakeScanRequest("c"), "a complete scan is asked for");
            Check.True(!catalog.TakeScanRequest("c"), "once");
            Check.Equal(ScanOutcome.Unchanged, catalog.Scan("c"), "and it finds exactly what is left: nothing is held back");
            Check.Equal(RootState.UpToDate, catalog.GetStatus("c").State);

            // The folder is put back: its entries return with a scan (additions have no limit).
            catalog.Flush();
            world.Root.ExcludeFolders = [];
            catalog = world.NewCatalog();
            catalog.LoadSaved();
            Check.True(catalog.TakeScanRequest("c"), "a scan is asked for again");
            Check.Equal(ScanOutcome.Updated, catalog.Scan("c"));
            Check.Equal(before, catalog.GetStatus("c").EntryCount, "everything is back");

            // A new exclusion together with a real loss: the exclusion is not counted, the loss is.
            catalog.Flush();
            world.Root.ExcludeFolders = ["Windows\\Temp"];
            world.Archive.Remove("Users");
            catalog = world.NewCatalog();
            catalog.LoadSaved();
            Check.Equal(ScanOutcome.KeptPreviousDropNotConfirmed, catalog.Scan("c"), "the missing folder is a suspicious drop");
            Check.Equal(1, Found(catalog, "contratto"), "and the index is kept");
        });

        runner.Test("an index saved by a version without exclusions by folder is brought in line when loaded", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("c");
            // As written by 0.1.1: no record of the exclusions the index was made with.
            File.Delete(Path.Combine(world.Temp.Root, "scan-state.json"));
            world.Root.ExcludeFolders = ["Windows"];
            catalog = world.NewCatalog();
            catalog.LoadSaved();
            Check.Equal(0, Found(catalog, "system32"));
            Check.True(!catalog.TakeScanRequest("c"), "no scan is forced: the update mode decides, as after any start");
            Check.True(world.Log.Any(m => m.Contains("left out by the exclusions")), "logged, as a count");
        });

        runner.Group("Exclusions: what is proposed for a system disk");

        runner.Test("a whole drive, the users folder, one profile: the system and temporary folders inside them", () =>
        {
            var drive = SuggestedExclusions.For(@"C:\");
            Check.True(drive.Contains(@"Windows\Temp") && drive.Contains(@"Users\*\AppData\Local") && drive.Contains(@"Windows\WinSxS"), "whole drive");
            Check.Sequence(SuggestedExclusions.WindowsLocations, drive, "a drive gets the whole list");
            Check.Sequence(drive, SuggestedExclusions.For("c:"), "with or without the separator");
            Check.Sequence([@"*\AppData\Local", @"*\AppData\LocalLow"], SuggestedExclusions.For(@"C:\Users"));
            Check.Sequence([@"AppData\Local", @"AppData\LocalLow"], SuggestedExclusions.For(@"D:\Users\anna\"));
            Check.Sequence(["Temp", "Prefetch", "SoftwareDistribution", "Logs", "WinSxS", "servicing", "Installer"], SuggestedExclusions.For(@"C:\WINDOWS"));
            Check.Equal(0, SuggestedExclusions.For(@"C:\Users\anna\Documents").Count, "an ordinary folder: nothing");
            Check.Equal(0, SuggestedExclusions.For(@"C:\Users\anna\AppData\Local").Count, "the folder itself was chosen: nothing");
            Check.Equal(0, SuggestedExclusions.For(@"\\server\share").Count, "a network share: nothing");
            Check.Equal(0, SuggestedExclusions.For("").Count);
        });

        runner.Test("only what is there is proposed, and only what is not left out yet", () =>
        {
            var asked = new List<string>();
            var found = SuggestedExclusions.For(@"D:\", path =>
            {
                asked.Add(path);
                return path.Contains("Users", StringComparison.Ordinal);
            });
            Check.Sequence([@"Users\*\AppData\Local", @"Users\*\AppData\LocalLow"], found, "a data disk with a Users folder and no Windows folder");
            Check.True(asked.All(p => !p.Contains('*')), "the disk is asked only for the part of a path without *");
            var root = new RootConfig { Path = @"D:\", ExcludeFolders = [@"users\*\appdata\local", "Altro"] };
            Check.Sequence([@"Users\*\AppData\LocalLow"], SuggestedExclusions.Missing(root, found));
            Check.Equal(0, SuggestedExclusions.ForDisk(@"Q:\Documents\Clients", TimeSpan.FromSeconds(5)).Count, "nothing to propose: the disk is not even asked");
        });

        runner.Test("the list names locations of Windows only, and every entry is a valid exclusion", () =>
        {
            foreach (var location in SuggestedExclusions.WindowsLocations)
            {
                Check.True(ExclusionText.IsValidFolder(location), location);
                string first = location.Split('\\')[0];
                Check.True(first is "Windows" or "Users" or "ProgramData", $"{location}: below a folder of Windows itself");
            }
            var filter = new NameFilter([], SuggestedExclusions.For(@"C:\"));
            Check.True(filter.IsExcludedPath(["Users", "anna", "AppData", "Local", "Temp", "x.txt"]), "anything below a proposed folder");
            Check.True(!filter.IsExcludedPath(["Users", "anna", "Documents", "Local"]), "not what only looks like it");
            Check.True(!filter.IsExcludedPath(["Users", "anna", "AppData", "Roaming", "x"]), "the settings of programs that follow the user stay");
        });

        runner.Test("exclusions typed in Settings: one per line, full paths shortened, nothing repeated", () =>
        {
            Check.Sequence(["*.tmp", "Thumbs.db"], ExclusionText.ParseNames(" *.tmp \r\n\r\nThumbs.db\n*.TMP\n"));
            string archive = OperatingSystem.IsWindows() ? @"C:\" : "/c";
            string inside = OperatingSystem.IsWindows() ? @"C:\Windows\Temp" : "/c/Windows/Temp";
            Check.Sequence([@"Windows\Temp", @"Users\*\AppData\Local", "Dati"],
                ExclusionText.ParseFolders($"{inside}\n \"Users/*/AppData/Local/\" \n\\Dati\\\nwindows\\temp", archive));
            Check.Equal("a" + Environment.NewLine + "b", ExclusionText.ToText(["a", "b"]));
            Check.True(!ExclusionText.IsValidFolder(@"D:\Altro") && !ExclusionText.IsValidFolder(@"\\server\x") && !ExclusionText.IsValidFolder(" "), "not paths below the archive");

            var config = new AppConfig { Roots = [new RootConfig { Id = "a", Label = "A", Path = OperatingSystem.IsWindows() ? @"C:\x" : "/x", ExcludeFolders = [@"E:\fuori"] }] };
            Check.True(config.Validate().Contains("root.excludeFolders.invalid:a"), "refused when the settings are confirmed");
            Check.True(StatusText.Problems(["root.excludeFolders.invalid:a"])[0].Contains("Windows\\Temp", StringComparison.Ordinal), "with a message that shows how");

            UiText.SetLanguage("en");
            string offer = ExclusionText.Offer([@"Windows\Temp", @"Users\*\AppData\Local"]);
            Check.True(offer.StartsWith("This archive holds 2 ", StringComparison.Ordinal) && offer.Contains("installed for one user", StringComparison.Ordinal), "what is offered and what is lost");
            Check.True(offer.EndsWith(@"Windows\Temp" + Environment.NewLine + @"Users\*\AppData\Local", StringComparison.Ordinal), "the folders are listed before the user accepts");
            Check.Equal("", ExclusionText.Offer([]));
            var root = new RootConfig { Label = "A", Path = "x" };
            Check.Equal("", ExclusionText.Note(root, 0));
            Check.True(ExclusionText.Note(root, 3).Contains("can be left out", StringComparison.Ordinal), "offered, not applied");
            root.ExcludeFolders = ["a", "b"];
            Check.True(ExclusionText.Note(root, 3).StartsWith("2 folders", StringComparison.Ordinal), "what is left out is said");
            UiText.SetLanguage("auto");
        });

        runner.Test("config.json: exclusions by folder are saved; a file of version 0.1.1 loads without them and stays as it is", () =>
        {
            const string old = """
                { "roots": [ { "id": "c", "label": "Disco", "path": "C:\\", "kind": "local", "update": "daily", "updateTime": "13:00", "futureKey": 1 } ],
                  "hotkey": "Ctrl+Shift+Space", "excludeNames": ["*.tmp"], "dropFolder": { "enabled": false } }
                """;
            var config = AppConfig.Parse(old);
            Check.Equal(0, config.Roots[0].ExcludeFolders.Count, "an archive already configured does not change by itself");
            Check.Equal(180, config.UpdateWhenClosedSeconds, "default wait with the window closed");
            config.Roots[0].ExcludeFolders.Add(@"Windows\Temp");
            config.UpdateWhenClosedSeconds = 60;
            var again = AppConfig.Parse(config.ToJson());
            Check.Sequence([@"Windows\Temp"], again.Roots[0].ExcludeFolders);
            Check.Equal(60, again.UpdateWhenClosedSeconds);
            Check.True(again.ToJson().Contains("futureKey") && again.ToJson().Contains("dropFolder"), "unknown keys are kept");
            Check.Equal(UpdateMode.Daily, again.Roots[0].Mode);

            var changes = ConfigChanges.Compare(config, again);
            Check.True(!changes.RestartIndexing, "the same exclusions: nothing restarts");
            again.Roots[0].ExcludeFolders.Add("Altro");
            changes = ConfigChanges.Compare(config, again);
            Check.True(changes.RestartIndexing && !changes.UnchangedRootIds.Contains("c"), "other exclusions: the archive is put together again");
            again.UpdateWhenClosedSeconds = 0;
            Check.True(again.Validate().Contains("updateWhenClosedSeconds.invalid"), "a wait of zero seconds is refused");
        });

        runner.Group("The changes file");

        runner.Test("changes are saved apart from the index file, which keeps the format of 0.1.0 and is not written again", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("c");
            string indexFile = catalog.IndexFilePath("c"), changesFile = catalog.ChangesFilePath("c");
            byte[] large = File.ReadAllBytes(indexFile);
            Check.True(!File.Exists(changesFile), "nothing changed yet");

            world.Archive.Add("Dati/nuovo.pdf", "Dati/Nuova/dentro.pdf");
            world.Archive.Remove("Windows/Temp/giu");
            catalog.UpdateFolders("c", [world.Archive.PathOf("Dati"), world.Archive.PathOf("Windows/Temp")]);
            var status = catalog.GetStatus("c");
            Check.True(status.PendingChanges > 0 && status.ChangedFolders == 3, $"{status.PendingChanges} entries in {status.ChangedFolders} folders wait in the small part");
            catalog.Flush();
            Check.Sequence(large, File.ReadAllBytes(indexFile), "the index file is untouched");
            Check.True(File.Exists(changesFile), "the changes have their own file");

            // Someone goes back to 0.1.1: it reads the index file alone, a valid older state, and scans again.
            var asOld = SnapshotFile.TryLoad(indexFile, world.Archive.Root)!;
            Check.True(!MemoryArchive.Paths(asOld).Contains("Dati/nuovo.pdf") && MemoryArchive.Paths(asOld).Contains("Windows/Temp/giu/b.txt"), "the state of the last merge");

            var restarted = world.NewCatalog();
            restarted.LoadSaved();
            Check.Sequence(world.Archive.ExpectedOrder(world.Names), Paths(restarted), "index file and changes together give the present state");
            Check.Equal(status.PendingChanges, restarted.GetStatus("c").PendingChanges);

            // Putting the parts together writes the index file and removes the changes file.
            restarted.MergeNow("c");
            Check.True(!File.Exists(changesFile), "no changes file after a merge");
            Check.True(SnapshotFile.TryLoad(indexFile, world.Archive.Root)!.ContentEquals(restarted.ToSnapshot("c")!), "the index file holds everything");
            Check.Equal(1, restarted.GetStatus("c").Merges);
        });

        runner.Test("the index file is read straight into the index; one that is not in the order of a scan is put in order", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("c");
            string file = catalog.IndexFilePath("c");
            var direct = SnapshotFile.TryLoadIndex(file, world.Archive.Root, "Disco", out byte[]? hash, out DateTime time);
            Check.True(direct is not null && hash is { Length: 32 }, "read directly");
            Check.True(direct!.ContentEquals(catalog.ToSnapshot("c")!), "with the same content");
            Check.Equal(catalog.GetStatus("c").IndexTimeUtc, time, "and the time of the scan");
            Check.True(SnapshotFile.TryLoadIndex(file, world.Archive.Root + "x", "Disco", out _, out _) is null, "written for another folder");
            byte[] bytes = File.ReadAllBytes(file);
            for (int cut = 0; cut < bytes.Length; cut += Math.Max(1, bytes.Length / 40))
            {
                File.WriteAllBytes(file, bytes[..cut]);
                Check.True(SnapshotFile.TryLoadIndex(file, world.Archive.Root, "Disco", out _, out _) is null, $"cut at {cut} bytes");
            }
            byte[] damaged = (byte[])bytes.Clone();
            damaged[^40] ^= 1;
            File.WriteAllBytes(file, damaged);
            Check.True(SnapshotFile.TryLoadIndex(file, world.Archive.Root, "Disco", out _, out _) is null, "damaged");

            // A good file with the entries of a folder in another order, as a program other than this one could write it.
            var shuffled = new RootSnapshot(world.Archive.Root, DateTime.UtcNow, ["b.txt", "Dir", "a.txt", "z.txt", "y.txt"], [-1, -1, -1, 1, 1], [false, true, false, false, false]);
            SnapshotFile.Save(file, shuffled);
            Check.True(SnapshotFile.TryLoadIndex(file, world.Archive.Root, "Disco", out _, out _) is null, "not read directly");
            File.Delete(Path.Combine(world.Temp.Root, "scan-state.json"));
            var loaded = world.NewCatalog();
            loaded.LoadSaved();
            Check.Sequence(["a.txt", "b.txt", "Dir/", "Dir/y.txt", "Dir/z.txt"], Paths(loaded), "read the slow way and put in order");
        });

        runner.Test("a changes file that is damaged, or belongs to another index file, is ignored", () =>
        {
            using var world = new World();
            var catalog = world.NewCatalog();
            catalog.Scan("c");
            world.Archive.Add("Dati/nuovo.pdf");
            catalog.UpdateFolders("c", [world.Archive.PathOf("Dati")]);
            catalog.Flush();
            string changesFile = catalog.ChangesFilePath("c");
            byte[] good = File.ReadAllBytes(changesFile);

            byte[] bad = (byte[])good.Clone();
            bad[bad.Length / 2] ^= 0x40;
            File.WriteAllBytes(changesFile, bad);
            var loaded = world.NewCatalog();
            loaded.LoadSaved();
            Check.Equal(0, Found(loaded, "nuovo"), "damaged: the index file alone is used");
            Check.True(loaded.GetStatus("c").HasCompleteIndex, "which is a complete index");

            // The index file is written again (a merge elsewhere): the old changes no longer belong to it.
            File.WriteAllBytes(changesFile, good);
            var other = world.NewCatalog();
            other.LoadSaved();
            Check.Equal(1, Found(other, "nuovo"), "intact: applied");
            world.Archive.Add("Dati/altro.pdf");
            other.UpdateFolders("c", [world.Archive.PathOf("Dati")]);
            other.MergeNow("c");
            File.WriteAllBytes(changesFile, good);
            var last = world.NewCatalog();
            last.LoadSaved();
            Check.Sequence(world.Archive.ExpectedOrder(world.Names), Paths(last), "the changes of another index file are not applied twice or badly");

            Check.True(ChangesFile.TryLoad(changesFile, new byte[32]) is null, "another hash");
            Check.True(ChangesFile.TryLoad(Path.Combine(world.Temp.Root, "nothing.bin"), new byte[32]) is null, "no file");
        });

        runner.Test("the small part is put together with the large one when it has grown, not before", () =>
        {
            using var world = new World();
            world.Options.MergeMinimum = world.Options.MergeMaximum = 12;
            world.Options.MergeMinGap = TimeSpan.Zero;
            var catalog = world.NewCatalog();
            catalog.Scan("c");
            for (int i = 0; i < 4; i++) world.Archive.Add($"Dati/uno {i}.pdf");
            catalog.UpdateFolders("c", [world.Archive.PathOf("Dati")]);
            Check.Equal(0, catalog.GetStatus("c").Merges, "a few changes stay in the small part");
            Check.True(catalog.GetStatus("c").PendingChanges is > 0 and <= 12, "within the limit");
            for (int i = 0; i < 10; i++) world.Archive.Add($"Dati/due {i}.pdf");
            catalog.UpdateFolders("c", [world.Archive.PathOf("Dati")]);
            Check.Equal(1, catalog.GetStatus("c").Merges, "many: the parts are put together");
            Check.Equal(0, catalog.GetStatus("c").PendingChanges);
            Check.True(world.Log.Any(m => m.Contains("parts put together")), "and the log says so");
            Check.Sequence(world.Archive.ExpectedOrder(world.Names), Paths(catalog));
            Check.True(SnapshotFile.TryLoad(catalog.IndexFilePath("c"), world.Archive.Root)!.ContentEquals(catalog.ToSnapshot("c")!), "the index file is written at once");
            var options = new CatalogOptions();
            Check.Equal(20_000, options.MergeLimit(100_000));
            Check.Equal(250_000, options.MergeLimit(5_000_000));
            Check.Equal(125_000, options.MergeLimit(1_000_000));

            // Folders that change all day fill the small part again at once: the parts are not put together each time.
            Check.True(options.ShouldMerge(1_000_000, 130_000, null), "over the limit, never merged since the start: now");
            Check.True(!options.ShouldMerge(1_000_000, 130_000, TimeSpan.FromMinutes(10)), "merged ten minutes ago: not again yet");
            Check.True(options.ShouldMerge(1_000_000, 130_000, TimeSpan.FromHours(2)), "after the gap");
            Check.True(options.ShouldMerge(1_000_000, 510_000, TimeSpan.FromMinutes(1)), "four times over the limit: at once");
            Check.True(!options.ShouldMerge(1_000_000, 120_000, null), "under the limit: never");
        });
    }
}
