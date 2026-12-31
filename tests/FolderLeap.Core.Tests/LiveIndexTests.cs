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
