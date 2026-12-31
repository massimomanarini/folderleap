namespace FolderLeap.Core.Tests;

/// <summary>
/// The central promise of the index in two parts: after any sequence of changes, whatever was merged or
/// saved and loaded in between, searching gives exactly what an index built from scratch gives for the
/// same content, in the same order.
/// </summary>
public static class LiveIndexTests
{
    sealed class Node(bool dir)
    {
        public readonly bool Dir = dir;
        public readonly Dictionary<string, Node> Children = new(StringComparer.Ordinal);
    }

    /// <summary>A made-up archive in memory, changed at random.</summary>
    sealed class Model(Random random)
    {
        // Few words on purpose: many equal scores, many names found also in the folders above.
        static readonly string[] Words =
        [
            "Rossi", "rossi", "ROSSI", "Bianchi", "Contratti", "contratti", "Fatture", "nota", "Nota credito", "a", "b", "ab",
            "\u00C9cru", "caff\u00E8", "2024", "2025", "piano", "rosa", "zeta-1", "x\uD800y", "r", "ro", "de rossi", "fattura",
        ];

        public readonly Node Root = new(true);
        /// <summary>Folders whose content changed since the last call to <see cref="TakeDirty"/>, as paths.</summary>
        readonly HashSet<string> _dirty = new(StringComparer.Ordinal);

        public string Name(bool dir)
        {
            string name = Words[random.Next(Words.Length)];
            if (random.Next(3) == 0) name += " " + Words[random.Next(Words.Length)];
            if (random.Next(3) == 0) name += " " + random.Next(30);
            return dir || random.Next(5) == 0 ? name : name + (random.Next(4) == 0 ? ".txt" : ".pdf");
        }

        public List<(string[] Path, Node Node)> All(bool foldersOnly)
        {
            var result = new List<(string[], Node)>();
            if (foldersOnly) result.Add(([], Root));
            void Visit(Node node, string[] path)
            {
                foreach (var (name, child) in node.Children.OrderBy(c => c.Key, StringComparer.Ordinal))
                {
                    string[] mine = [.. path, name];
                    if (child.Dir || !foldersOnly) result.Add((mine, child));
                    if (child.Dir) Visit(child, mine);
                }
            }
            Visit(Root, []);
            return result;
        }

        public Node? Find(IReadOnlyList<string> path)
        {
            var node = Root;
            foreach (var name in path)
                if (!node.Dir || !node.Children.TryGetValue(name, out node!)) return null;
            return node;
        }

        void Touch(string[] folder) => _dirty.Add(string.Join('\0', folder));

        /// <summary>Something was deleted: the file system reports the deletion of everything inside it, folder by folder.</summary>
        void TouchGone(string[] parent, string name, Node node)
        {
            Touch(parent);
            if (!node.Dir) return;
            Touch([.. parent, name]);
            foreach (var (childName, child) in node.Children) TouchGone([.. parent, name], childName, child);
        }

        /// <summary>Something new appeared: the file system reports its folder, and every folder that has something in it below.</summary>
        void TouchNew(string[] parent, string name, Node node)
        {
            Touch(parent);
            if (!node.Dir) return;
            foreach (var (childName, child) in node.Children) TouchNew([.. parent, name], childName, child);
        }

        public List<string[]> TakeDirty()
        {
            var result = _dirty.Select(d => d.Length == 0 ? [] : d.Split('\0')).ToList();
            _dirty.Clear();
            return result;
        }

        Node Subtree(int depth)
        {
            var node = new Node(true);
            int children = random.Next(depth > 2 ? 2 : 5);
            for (int i = 0; i < children; i++)
            {
                bool dir = random.Next(3) == 0;
                node.Children.TryAdd(Name(dir), dir ? Subtree(depth + 1) : new Node(false));
            }
            return node;
        }

        public void Fill(int entries)
        {
            for (int i = 0; i < entries; i++) AddSomething();
            _dirty.Clear();
        }

        void AddSomething()
        {
            var folders = All(foldersOnly: true);
            var (path, folder) = folders[random.Next(folders.Count)];
            bool dir = random.Next(3) == 0;
            string name = Name(dir);
            var added = dir ? (random.Next(2) == 0 ? Subtree(0) : new Node(true)) : new Node(false);
            if (folder.Children.TryAdd(name, added)) TouchNew(path, name, added);
        }

        /// <summary>One random change: something added, removed, renamed, moved, or turned from file to folder.</summary>
        public void Change()
        {
            var everything = All(foldersOnly: false);
            int kind = everything.Count == 0 ? 0 : random.Next(10);
            if (kind <= 3)
            {
                AddSomething();
                return;
            }
            var (path, node) = everything[random.Next(everything.Count)];
            string[] parentPath = path[..^1];
            var parent = Find(parentPath)!;
            switch (kind)
            {
                case 4 or 5:        // removed, with all it contains
                    parent.Children.Remove(path[^1]);
                    TouchGone(parentPath, path[^1], node);
                    break;
                case 6 or 7:        // renamed: sometimes only the case changes
                    string name = random.Next(4) == 0 ? Flip(path[^1]) : Name(node.Dir);
                    if (parent.Children.ContainsKey(name)) break;
                    parent.Children.Remove(path[^1]);
                    parent.Children[name] = node;
                    Touch(parentPath);
                    Touch(path);        // a rename is reported with the old path too (IndexService.OnRenamed)
                    break;
                case 8:             // moved to another folder
                    var folders = All(foldersOnly: true).Where(f => !StartsWith(f.Path, path)).ToList();
                    var (targetPath, target) = folders[random.Next(folders.Count)];
                    if (target.Children.ContainsKey(path[^1])) break;
                    parent.Children.Remove(path[^1]);
                    target.Children[path[^1]] = node;
                    Touch(parentPath);
                    Touch(targetPath);
                    Touch(path);
                    break;
                default:            // a file where there was a folder, or the other way round
                    var replacement = node.Dir ? new Node(false) : Subtree(1);
                    TouchGone(parentPath, path[^1], node);
                    parent.Children[path[^1]] = replacement;
                    TouchNew(parentPath, path[^1], replacement);
                    break;
            }
        }

        static string Flip(string name) => name == name.ToUpperInvariant() ? name.ToLowerInvariant() : name.ToUpperInvariant();

        static bool StartsWith(string[] path, string[] prefix) => path.Length >= prefix.Length && path.AsSpan(0, prefix.Length).SequenceEqual(prefix);

        public static List<DirectoryItem> Listing(Node folder)
        {
            var items = folder.Children.Select(c => new DirectoryItem(c.Key, c.Value.Dir, false)).ToList();
            items.Sort(FolderTree.ByName);
            return items;
        }

        /// <summary>The list a complete scan gives, computed in the simplest way.</summary>
        public RootSnapshot Snapshot()
        {
            var names = new List<string>();
            var parents = new List<int>();
            var isDir = new List<bool>();
            var pending = new Stack<(Node Node, int Id)>();
            pending.Push((Root, -1));
            while (pending.TryPop(out var folder))
            {
                var inner = new List<(Node, int)>();
                foreach (var item in Listing(folder.Node))
                {
                    names.Add(item.Name);
                    parents.Add(folder.Id);
                    isDir.Add(item.IsDirectory);
                    if (item.IsDirectory) inner.Add((folder.Node.Children[item.Name], names.Count - 1));
                }
                for (int i = inner.Count - 1; i >= 0; i--) pending.Push(inner[i]);
            }
            return new RootSnapshot("/model", DateTime.UnixEpoch, [.. names], [.. parents], [.. isDir]);
        }
    }

    /// <summary>Reads again the changed folders of the model into the index, as an update of single folders does.</summary>
    static ArchiveIndex Update(ArchiveIndex index, Model model, List<string[]> dirty, Random random)
    {
        var tree = FolderTree.OverIndex(index);
        var toWalk = new List<int>();
        foreach (var path in dirty.OrderBy(_ => random.Next()))
        {
            int folder = tree.FindClosestFolder(path);
            // A folder that is gone is settled by reading the one above it.
            while (model.Find(tree.PathNames(folder)) is not { Dir: true }) folder = tree.ParentOf(folder);
            if (tree.IsDead(folder)) continue;
            var queue = new Queue<int>();
            queue.Enqueue(folder);
            while (queue.TryDequeue(out int next))
            {
                if (tree.IsDead(next)) continue;
                toWalk.Clear();
                tree.SetChildren(next, Model.Listing(model.Find(tree.PathNames(next))!), toWalk);
                foreach (int child in toWalk) queue.Enqueue(child);
            }
        }
        if (model.All(foldersOnly: false).Count != tree.Count)
            throw new CheckException($"entries in the tree after reading the changed folders: expected {model.All(foldersOnly: false).Count}, got {tree.Count}\n" +
                $"index before: {string.Join(" | ", MemoryArchive.Paths(index.ToSnapshot("/m", DateTime.UnixEpoch)))}\n" +
                $"model now:    {string.Join(" | ", MemoryArchive.Paths(model.Snapshot()))}\n" +
                $"dirty: {string.Join(" | ", dirty.Select(d => string.Join('/', d)))}");
        return index.Apply(tree.TakeChanges());
    }

    static readonly string[] QueryPieces =
    [
        "rossi", "ros", "r", "ro", "contratti", "contr", "fatt", "fatture", "nota", "credito", "a", "b", "ab", "ecru", "caffe", "2024", "20",
        "piano", "rosa", "zeta", "1", "x", "y", "pdf", "txt", "de", "bianchi", "zz", "rosi", "contrati", "fatura", "bianci", "pianno",
    ];

    static string RandomQuery(Random random)
    {
        int words = 1 + random.Next(3);
        return string.Join(' ', Enumerable.Range(0, words).Select(_ => QueryPieces[random.Next(QueryPieces.Length)]));
    }

    static List<string> Describe(ArchiveIndex index, List<Hit> hits) =>
        hits.Select(h => $"{string.Join('/', index.RelativeNames(h.Id))}{(index.IsDirectory(h.Id) ? "/" : "")}={h.Score}").ToList();

    static CatalogView View(ArchiveIndex index) => new([new RootConfig { Id = "m", Label = index.Label, Path = "/model" }], [index]);

    /// <summary>Everything that must be the same between an index that lived through changes and one built now.</summary>
    static void SameAsFromScratch(ArchiveIndex live, Model model, Random random, string when, int queries = 6)
    {
        var snapshot = model.Snapshot();
        var fresh = ArchiveIndex.FromSnapshot("Archivio", snapshot);
        Check.Equal(fresh.Count, live.Count, $"{when}: entries");
        if (!live.ContentEquals(snapshot))
            throw new CheckException($"{when}: content differs\nexpected {string.Join(" | ", MemoryArchive.Paths(snapshot))}\ngot      {string.Join(" | ", MemoryArchive.Paths(live.ToSnapshot("/model", DateTime.UnixEpoch)))}");
        Check.True(live.ToSnapshot("/model", DateTime.UnixEpoch).ContentEquals(snapshot), $"{when}: the list made from the index");

        var everything = model.All(foldersOnly: false);
        for (int n = 0; n < queries; n++)
        {
            string query = RandomQuery(random);
            int max = random.Next(5) == 0 ? random.Next(0, 4) : random.Next(1, 60);
            Dictionary<int, int>? liveUsage = null, freshUsage = null;
            if (random.Next(3) == 0 && everything.Count > 0)
            {
                liveUsage = [];
                freshUsage = [];
                for (int u = random.Next(1, 6); u > 0; u--)
                {
                    var (path, node) = everything[random.Next(everything.Count)];
                    int uses = random.Next(-2, 14);
                    int a = live.FindEntry(path, node.Dir), b = fresh.FindEntry(path, node.Dir);
                    Check.True(a >= 0 && b >= 0, $"{when}: every entry can be found by its path");
                    liveUsage[a] = uses;
                    freshUsage[b] = uses;
                }
            }
            var expected = Describe(fresh, fresh.Search(query, max, freshUsage));
            var actual = Describe(live, live.Search(query, max, liveUsage));
            if (!expected.SequenceEqual(actual))
                throw new CheckException($"{when}: query [{query}], max {max}{(liveUsage is null ? "" : ", with usage")}, {live.PendingChanges} pending\n" +
                                         $"expected {string.Join(" | ", expected)}\ngot      {string.Join(" | ", actual)}");
            Check.Equal(View(fresh).Correct(query), View(live).Correct(query), $"{when}: correction of [{query}]");
        }
    }

    public static void Register(TestRunner runner)
    {
        runner.Group("Index in two parts: same results as an index built from scratch");

        runner.Test("names that are not valid Unicode come back exactly, also from the small part", () =>
        {
            string[] odd = ["x\uD800y.pdf", "\uDC00", "a\uD83D\uDE00b", "\uD800\uDC00\uD800", "caff\u00E8 \u4E2D\u6587", "\uFFFF\u0001"];
            var snapshot = new RootSnapshot("/m", DateTime.UnixEpoch, ["Dir", .. odd.Order(StringComparer.Ordinal)], [-1, .. odd.Select(_ => 0)], [true, .. odd.Select(_ => false)]);
            snapshot = FolderTree.FromSnapshot(snapshot).ToSnapshot("/m", DateTime.UnixEpoch, out _);
            var index = ArchiveIndex.FromSnapshot("A", snapshot);
            Check.True(index.ContentEquals(snapshot), "large part");
            Check.True(index.ToSnapshot("/m", DateTime.UnixEpoch).ContentEquals(snapshot), "names read back");

            var tree = FolderTree.OverIndex(index);
            var items = odd.Select(n => new DirectoryItem(n, false, false)).Append(new DirectoryItem("\uD801 new", false, false)).ToList();
            items.Sort(FolderTree.ByName);
            tree.SetChildren(tree.FindClosestFolder(["Dir"]), items);
            var changed = index.Apply(tree.TakeChanges());
            Check.Equal(odd.Length + 2, changed.Count);
            var names = MemoryArchive.Paths(changed.ToSnapshot("/m", DateTime.UnixEpoch));
            foreach (var name in odd.Append("\uD801 new")) Check.True(names.Contains("Dir/" + name), "kept exactly: " + string.Join(' ', name.Select(c => ((int)c).ToString("X4"))));
            Check.True(changed.Merged().ToSnapshot("/m", DateTime.UnixEpoch).ContentEquals(changed.ToSnapshot("/m", DateTime.UnixEpoch)), "and after merging");
            Check.Equal(1, changed.Search("new", 5).Count, "and found");
        });

        runner.Test("a folder is found by name in both parts: exactly first, then ignoring case, never a file", () =>
        {
            string[] names = ["alfa", "Beta", "beta", "BETA.txt", "Gamma", "gamma.txt", "delta", "Zeta"];
            bool[] dirs = [true, true, true, false, true, false, false, true];
            var sorted = names.Zip(dirs).OrderBy(p => p.First, Comparer<string>.Create(FolderTree.CompareNames)).ToArray();
            var snapshot = new RootSnapshot("/m", DateTime.UnixEpoch, [.. sorted.Select(p => p.First)], [.. sorted.Select(_ => -1)], [.. sorted.Select(p => p.Second)]);
            var large = ArchiveIndex.FromSnapshot("A", snapshot);
            // The same content, but held in the small part: the archive folder is read again with one more file.
            var tree = FolderTree.OverIndex(large);
            var items = sorted.Select(p => new DirectoryItem(p.First, p.Second, false)).Append(new DirectoryItem("in pi\u00F9.txt", false, false)).ToList();
            items.Sort(FolderTree.ByName);
            tree.SetChildren(FolderTree.Root, items);
            var small = large.Apply(tree.TakeChanges());
            Check.True(small.ChangedFolders == 1 && large.ChangedFolders == 0, "one index with the folder in the large part, one with it in the small part");
            foreach (var index in new[] { large, small })
            {
                string Found(string name) => index.FindChildFolder(ArchiveIndex.RootFolder, name) is >= 0 and var f ? index.NameOfFolder(f) : "-";
                Check.Equal("alfa", Found("alfa"));
                Check.Equal("Beta", Found("Beta"), "exact");
                Check.Equal("beta", Found("beta"), "exact, though another name differs only by case");
                Check.Equal("Beta", Found("BETA"), "ignoring case: the first of them");
                Check.Equal("Gamma", Found("gamma"));
                Check.Equal("Zeta", Found("zeta"));
                Check.Equal("-", Found("delta"), "a file is not a folder");
                Check.Equal("-", Found("gamma.txt"));
                Check.Equal("-", Found("omega"));
                Check.Equal("-", Found(""));
                Check.Equal(-2, index.FindFolder(["BETA"]), "following a path wants the exact name");
                Check.True(index.FindFolder(["beta"]) >= 0 && index.FindEntry(["delta"], false) >= 0 && index.FindEntry(["delta"], true) < 0, "entries by path");
                Check.Equal(0, index.FindEntry([], true), "the archive folder itself");
            }
        });

        runner.Test("the index of an archive gives the results of the engine over plain lists", () =>
        {
            var random = new Random(11);
            for (int round = 0; round < 300; round++)
            {
                var model = new Model(random);
                model.Fill(random.Next(1, 120));
                var snapshot = model.Snapshot();
                var index = ArchiveIndex.FromSnapshot("Archivio", snapshot);
                var names = new List<string> { "Archivio" };
                var parents = new List<int> { -1 };
                var isDir = new List<bool> { true };
                for (int i = 0; i < snapshot.Count; i++)
                {
                    names.Add(snapshot.GetName(i));
                    parents.Add(snapshot.GetParent(i) + 1);
                    isDir.Add(snapshot.IsDirectory(i));
                }
                var plain = NameIndex.Create(names, parents, isDir);
                for (int n = 0; n < 10; n++)
                {
                    string query = RandomQuery(random);
                    int max = random.Next(1, 40);
                    var expected = plain.Search(query, max).Select(h => $"{plain.RelativePathOf(h.Id, '/')}{(plain.IsDirectory(h.Id) ? "/" : "")}={h.Score}").ToList();
                    Check.Sequence(expected, Describe(index, index.Search(query, max)), $"round {round}, [{query}]");
                    Check.Equal(plain.Correct(query), View(index).Correct(query), $"round {round}, correction of [{query}]");
                }
            }
        });

        foreach (int seed in new[] { 1, 2, 3, 4, 5, 6, 7, 8 })
        {
            runner.Test($"random changes, merges and saves: always the results of an index built from scratch (seed {seed})", () =>
            {
                var random = new Random(seed * 7919);
                int checks = 0, merges = 0, restores = 0, pendingSeen = 0;
                for (int round = 0; round < 150; round++)
                {
                    var model = new Model(random);
                    model.Fill(random.Next(0, round % 10 == 0 ? 300 : 60));
                    var index = ArchiveIndex.FromSnapshot("Archivio", model.Snapshot());
                    var large = index;      // the index as of the last merge: what the index file holds
                    int steps = random.Next(1, 25);
                    for (int step = 0; step < steps; step++)
                    {
                        for (int c = random.Next(1, 6); c > 0; c--) model.Change();
                        index = Update(index, model, model.TakeDirty(), random);
                        pendingSeen = Math.Max(pendingSeen, index.PendingChanges);
                        string when = $"seed {seed}, round {round}, step {step}";
                        SameAsFromScratch(index, model, random, when, queries: 3);
                        checks++;
                        int next = random.Next(12);
                        if (next == 0)
                        {
                            index = large = index.Merged();
                            Check.Equal(0, index.PendingChanges, "nothing left in the small part");
                            SameAsFromScratch(index, model, random, when + ", merged", queries: 2);
                            merges++;
                        }
                        else if (next == 1)
                        {
                            // What is written at exit, read back on the index file as it was.
                            var restored = large.WithSavedChanges(index.PendingListings());
                            Check.True(restored is not null, when + ": saved changes fit their index");
                            index = restored!;
                            SameAsFromScratch(index, model, random, when + ", saved and loaded", queries: 2);
                            restores++;
                        }
                    }
                }
                Check.True(checks > 1000 && merges > 50 && restores > 50 && pendingSeen > 50, $"the test did what it says: {checks} checks, {merges} merges, {restores} restores");
            });
        }

        runner.Test("a complete scan that finds little changed writes only to the small part, with the same result", () =>
        {
            var random = new Random(99);
            int small = 0, large = 0;
            for (int round = 0; round < 200; round++)
            {
                var model = new Model(random);
                model.Fill(random.Next(5, 150));
                var index = ArchiveIndex.FromSnapshot("Archivio", model.Snapshot());
                for (int step = 0; step < 4; step++)
                {
                    for (int c = random.Next(0, 8); c > 0; c--) model.Change();
                    model.TakeDirty();
                    var snapshot = model.Snapshot();
                    var tree = FolderTree.FromSnapshot(snapshot);
                    var changes = index.ChangesTo(tree, limit: 60);
                    if (changes is null)
                    {
                        index = ArchiveIndex.FromSnapshot("Archivio", snapshot);
                        large++;
                    }
                    else
                    {
                        if (index.ContentEquals(snapshot)) Check.Equal(0, changes.Count, "nothing changed, nothing to apply");
                        index = index.Apply(changes);
                        small++;
                    }
                    SameAsFromScratch(index, model, random, $"round {round}, step {step}", queries: 3);
                }
            }
            Check.True(small > 300 && large > 5, $"both ways were taken: {small} small, {large} large");
        });

        runner.Test("changes that do not fit the index are refused, not applied badly", () =>
        {
            var model = new Model(new Random(5));
            model.Fill(40);
            var index = ArchiveIndex.FromSnapshot("Archivio", model.Snapshot());
            Check.Throws<ArgumentException>(() => index.Apply([new FolderChange(0, [new ChangeItem("b", false), new ChangeItem("a", false)])]), "not sorted");
            Check.Throws<ArgumentException>(() => index.Apply([new FolderChange(0, [new ChangeItem("a", false), new ChangeItem("a", false)])]), "repeated");
            Check.Throws<ArgumentException>(() => index.Apply([new FolderChange(999_999, [])]), "unknown folder");
            Check.Throws<ArgumentException>(() => index.Apply([new FolderChange(0, [new ChangeItem("", false)])]), "no name");
            Check.True(index.WithSavedChanges([new SavedListing(["no such folder"], false, [])]) is null, "saved for another content");
            Check.True(index.WithSavedChanges([new SavedListing([], false, [new SavedItem("gone", true, true)])]) is null, "keeps a folder that is not there");
            Check.True(ReferenceEquals(index, index.Apply([])), "nothing to apply: the same index");
            Check.True(ReferenceEquals(index, index.Merged()), "nothing to merge: the same index");
        });
    }
}

/// <summary>
/// The same promise through the whole program: archives on a (made-up) disk, folders read again one by
/// one, complete scans, merges, restarts and exclusions, compared each time with a catalog that starts
/// from nothing.
/// </summary>
public static class LiveCatalogTests
{
    static readonly string[] Words = ["Rossi", "rossi", "Bianchi", "Contratti", "Fatture", "nota", "a", "ab", "caff\u00E8", "2024", "piano", "cache", "x\uD800y", "bozza"];
    static readonly string[] Queries = ["rossi", "ros", "contratti", "fatt", "nota", "a", "ab", "caffe", "2024", "20", "piano", "cache", "pdf", "tmp", "uno", "due", "bozza", "rosi", "pianno", "contrati"];

    sealed class World : IDisposable
    {
        public readonly TempFolder Temp = new();
        // One file in each archive is never touched: an archive that looks empty is never believed (rule 3).
        public readonly MemoryArchive Disk = new("uno/sempre.pdf", "due/sempre.pdf");
        public readonly Random Random;
        public readonly NameFilter Names = new(["*.tmp", "Thumbs.db"]);
        public List<string>[] ExcludeFolders = [[], []];
        public CatalogOptions Options = new() { SaveDelay = TimeSpan.FromHours(1), Walk = new WalkOptions { Tick = TimeSpan.FromMilliseconds(5) } };
        readonly HashSet<string> _dirty = new(StringComparer.Ordinal);
        int _fresh;

        public World(int seed)
        {
            Random = new Random(seed);
        }

        public static readonly string[] Ids = ["uno", "due"];

        public RootConfig[] Roots() =>
        [
            new() { Id = "uno", Label = "Uno", Path = Disk.PathOf("uno"), ExcludeFolders = [.. ExcludeFolders[0]] },
            new() { Id = "due", Label = "Due rossi", Path = Disk.PathOf("due"), ExcludeFolders = [.. ExcludeFolders[1]] },
        ];

        public Catalog NewCatalog(string? data = null) => new(Roots(), data ?? Temp.PathOf("data"), Names, Disk, null, null, Options);

        /// <summary>A catalog that knows nothing and reads everything now.</summary>
        public Catalog FromScratch()
        {
            var catalog = NewCatalog(Temp.PathOf("fresh" + _fresh++));
            foreach (var id in Ids) Check.Equal(ScanOutcome.Updated, catalog.Scan(id), "the reference scan");
            return catalog;
        }

        string Name(bool dir)
        {
            string name = Words[Random.Next(Words.Length)];
            if (Random.Next(3) == 0) name += " " + Words[Random.Next(Words.Length)];
            if (Random.Next(3) == 0) name += " " + Random.Next(20);
            return dir ? name : name + (Random.Next(6) == 0 ? ".tmp" : ".pdf");
        }

        void Touch(string folder) => _dirty.Add(folder.TrimEnd('/'));

        void TouchAllUnder(string folder)
        {
            Touch(folder);
            foreach (var path in Disk.AllPaths())
                if (path.EndsWith('/') && path.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal)) Touch(path);
        }

        static string Parent(string path) => path.TrimEnd('/') is var p && p.LastIndexOf('/') is var i && i >= 0 ? p[..i] : "";

        public void Fill(int entries)
        {
            for (int i = 0; i < entries; i++) Add();
            _dirty.Clear();
        }

        void Add()
        {
            var folders = Disk.AllFolders().Where(f => f.Length > 0).ToList();
            string folder = folders[Random.Next(folders.Count)];
            bool dir = Random.Next(3) == 0;
            string path = folder + "/" + Name(dir);
            if (Disk.AllPaths().Any(p => p.TrimEnd('/') == path)) return;
            if (!dir)
            {
                Disk.Add(path);
            }
            else
            {
                Disk.Add(path + "/");
                for (int i = Random.Next(4); i > 0; i--) Disk.Add(path + "/" + Name(false));
                if (Random.Next(3) == 0) Disk.Add(path + "/" + Name(true) + "/" + Name(false));
            }
            Touch(folder);
            if (dir) TouchAllUnder(path);
        }

        public void Change()
        {
            var all = Disk.AllPaths().Where(p => p.TrimEnd('/').Contains('/') && !p.EndsWith("/sempre.pdf", StringComparison.Ordinal)).ToList();
            int kind = all.Count == 0 ? 0 : Random.Next(8);
            if (kind <= 3)
            {
                Add();
                return;
            }
            string path = all[Random.Next(all.Count)];
            bool dir = path.EndsWith('/');
            path = path.TrimEnd('/');
            if (kind <= 5)
            {
                if (dir) TouchAllUnder(path);
                Touch(Parent(path));
                Disk.Remove(path);
                return;
            }
            // Renamed in place, or moved to another folder (also of the other archive).
            var folders = Disk.AllFolders().Where(f => f.Length > 0 && f != path && !f.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
            string target = kind == 6 ? Parent(path) : folders[Random.Next(folders.Count)];
            string to = target + "/" + (kind == 6 ? Name(dir) : path[(path.LastIndexOf('/') + 1)..]);
            if (!Disk.Move(path, to)) return;
            Touch(Parent(path));
            Touch(path);
            Touch(target);
        }

        /// <summary>Reads again the folders that changed, archive by archive, as the service does. Returns false when an update was held back.</summary>
        public bool Update(Catalog catalog)
        {
            bool applied = true;
            var dirty = _dirty.OrderBy(_ => Random.Next()).Select(Disk.PathOf).ToList();
            _dirty.Clear();
            foreach (var id in Ids)
            {
                var outcome = catalog.UpdateFolders(id, dirty);
                Check.True(outcome is UpdateOutcome.Updated or UpdateOutcome.Unchanged or UpdateOutcome.HeldBack, $"update of {id}: {outcome}");
                applied &= outcome != UpdateOutcome.HeldBack;
            }
            return applied;
        }

        public void Dispose() => Temp.Dispose();
    }

    static List<string> Results(Catalog catalog, string query, int max)
    {
        var view = catalog.Current;
        var result = view.SearchWithCorrection(query, max);
        var rows = result.Hits.Select(h => $"{view.DisplayPathOf(h.Id, "/", true)}{(view.IsDirectory(h.Id) ? "/" : "")}={h.Score}@{view.FullPathOf(h.Id)}").ToList();
        rows.Add("corrected: " + result.CorrectedQuery);
        return rows;
    }

    static void Same(Catalog live, World world, string when)
    {
        var fresh = world.FromScratch();
        foreach (var id in World.Ids)
        {
            var expected = fresh.ToSnapshot(id)!;
            var actual = live.ToSnapshot(id)!;
            if (!actual.ContentEquals(expected))
                throw new CheckException($"{when}: archive {id} differs\nexpected {string.Join(" | ", MemoryArchive.Paths(expected))}\ngot      {string.Join(" | ", MemoryArchive.Paths(actual))}");
            Check.Equal(fresh.GetStatus(id).EntryCount, live.GetStatus(id).EntryCount, $"{when}: entries of {id}");
        }
        for (int n = 0; n < 5; n++)
        {
            string query = string.Join(' ', Enumerable.Range(0, 1 + world.Random.Next(2)).Select(_ => Queries[world.Random.Next(Queries.Length)]));
            int max = world.Random.Next(1, 40);
            Check.Sequence(Results(fresh, query, max), Results(live, query, max), $"{when}: [{query}], max {max}");
        }
    }

    public static void Register(TestRunner runner)
    {
        runner.Group("Index in two parts: the whole program against a catalog that starts from nothing");

        runner.Test("recent use moves an entry up, in either part of the index and in any archive", () =>
        {
            using var world = new World(3);
            world.Disk.Add("uno/Rossi/Contratti/primo.pdf", "uno/Rossi/Contratti/secondo.pdf", "due/Bianchi/Contratti/terzo.pdf");
            var catalog = world.NewCatalog();
            foreach (var id in World.Ids) catalog.Scan(id);
            world.Disk.Add("due/Bianchi/Contratti/quarto appena arrivato.pdf");
            catalog.UpdateFolders("due", [world.Disk.PathOf("due/Bianchi/Contratti")]);
            var view = catalog.Current;
            Check.True(catalog.GetStatus("due").PendingChanges > 0, "the new file is in the small part");

            List<string> Names(Dictionary<int, int>? usage) => view.Search("pdf", 10, usage).Select(h => view.GetName(h.Id)).ToList();
            var plain = Names(null);
            Check.Equal(6, plain.Count, "the two files that are always there and the four of this test");
            foreach (string wanted in new[] { "secondo.pdf", "terzo.pdf", "quarto appena arrivato.pdf" })
            {
                int id = view.Search(wanted[..^4], 5).First(h => view.GetName(h.Id) == wanted).Id;
                var boosted = Names(new Dictionary<int, int> { [id] = 10 });
                Check.Equal(wanted, boosted[0], "ten recent uses bring it to the top");
                Check.Sequence(plain.Where(n => n != wanted), boosted.Skip(1), "and the others keep their order");
                Check.Equal(wanted, view.Search("pdf", 1, new Dictionary<int, int> { [id] = 10 }).Select(h => view.GetName(h.Id)).Single(),
                    "also when only one result is asked for: a folder is not left out because its files could not score enough without their uses");
            }
            Check.Sequence(plain, Names(new Dictionary<int, int> { [int.MaxValue - 5] = 3, [-1] = 3 }), "uses of entries that do not exist are ignored");
        });

        foreach (int seed in new[] { 1, 2, 3, 4, 5, 6 })
        {
            runner.Test($"two archives, random changes, scans, merges, restarts and exclusions (seed {seed})", () =>
            {
                using var world = new World(seed * 104729);
                // Some seeds merge all the time, some almost never.
                world.Options.MergeMinimum = world.Options.MergeMaximum = seed % 3 == 0 ? 100_000 : seed % 3 == 1 ? 25 : 0;
                world.Options.MergeMinGap = seed % 2 == 0 ? TimeSpan.Zero : TimeSpan.FromHours(1);
                world.Fill(40 + seed * 20);
                var catalog = world.NewCatalog();
                foreach (var id in World.Ids) catalog.Scan(id);
                int merges = 0, restarts = 0, held = 0, scans = 0, exclusions = 0;
                for (int step = 0; step < 60; step++)
                {
                    string when = $"seed {seed}, step {step}";
                    for (int c = world.Random.Next(1, 7); c > 0; c--) world.Change();
                    if (!world.Update(catalog))
                    {
                        // Too much was removed for single folders: complete scans decide, two when the drop is large.
                        held++;
                        foreach (var id in World.Ids)
                            for (int i = 0; i < 3 && catalog.Scan(id) is not (ScanOutcome.Updated or ScanOutcome.Unchanged); i++) { }
                    }
                    Same(catalog, world, when);

                    switch (world.Random.Next(10))
                    {
                        case 0:
                            foreach (var id in World.Ids) catalog.MergeNow(id);
                            Check.Equal(0, catalog.GetStatuses().Sum(s => s.PendingChanges), "nothing left in the small parts");
                            Same(catalog, world, when + ", merged");
                            merges++;
                            break;
                        case 1 or 2:
                            // The program is closed and started again: what was not merged must not be lost.
                            catalog.Flush();
                            catalog = world.NewCatalog();
                            catalog.LoadSaved();
                            Check.True(catalog.GetStatuses().All(s => s.HasCompleteIndex), when + ": loaded");
                            Same(catalog, world, when + ", restarted");
                            restarts++;
                            break;
                        case 3:
                            foreach (var id in World.Ids)
                                Check.Equal(ScanOutcome.Unchanged, catalog.Scan(id), when + ": a complete scan finds nothing to change");
                            scans++;
                            break;
                        case 4:
                            // The user changes what is left out, and the program starts again with the new rules.
                            catalog.Flush();
                            int entries = catalog.GetStatuses().Sum(s => s.EntryCount);
                            string[][] choices = [[], ["cache"], ["Fatture", "*\\bozza"], ["*\\*\\nota", "piano"], ["Rossi"]];
                            world.ExcludeFolders = [[.. choices[world.Random.Next(choices.Length)]], [.. choices[world.Random.Next(choices.Length)]]];
                            catalog = world.NewCatalog();
                            catalog.LoadSaved();
                            foreach (var id in World.Ids)
                            {
                                // What the new rules leave out is gone at once, so this scan is never held back for it;
                                // what they no longer leave out comes back with it.
                                var outcome = catalog.Scan(id);
                                Check.True(outcome is ScanOutcome.Updated or ScanOutcome.Unchanged, $"{when}: scan after new exclusions {outcome}, {entries} entries before");
                            }
                            Same(catalog, world, when + ", new exclusions");
                            exclusions++;
                            break;
                    }
                }
                Check.True(restarts > 3 && scans > 1 && exclusions > 1, $"the test did what it says: {merges} merges, {restarts} restarts, {scans} scans, {exclusions} exclusions, {held} held back");
            });
        }
    }
}
