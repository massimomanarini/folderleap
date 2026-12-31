namespace FolderLeap.Core.Tests;

/// <summary>
/// An archive that exists only in memory, to test scanning without a disk: folders can be changed,
/// made to fail, to answer slowly or never, and every reading is counted. Thread-safe.
/// </summary>
public sealed class MemoryArchive : IDirectoryLister, IVolumeInfo
{
    /// <summary>What kind of drive the archive says it is on; null: it cannot say.</summary>
    public VolumeFacts? Volume { get; set; }

    public VolumeFacts? Describe(string path) => Volume;

    sealed class Node(bool dir)
    {
        public readonly bool Dir = dir;
        public bool Link;
        public readonly Dictionary<string, Node> Children = new(StringComparer.Ordinal);
    }

    readonly Node _root = new(true);
    readonly Lock _gate = new();
    readonly Random _shuffle = new(7);

    public MemoryArchive(params string[] paths)
    {
        Root = OperatingSystem.IsWindows() ? @"M:\archive" : "/archive";
        Add(paths);
    }

    public string Root { get; }

    public bool Mounted { get; set; } = true;

    /// <summary>Folders (full paths) whose reading throws.</summary>
    public Dictionary<string, Func<Exception>> Failures { get; } = new(StringComparer.Ordinal);

    /// <summary>Folders (full paths) whose reading does not return until the handle is set.</summary>
    public Dictionary<string, ManualResetEventSlim> Blocks { get; } = new(StringComparer.Ordinal);

    /// <summary>Called before each reading, with the full path.</summary>
    public Action<string>? OnList { get; set; }

    /// <summary>Pause after each entry delivered, for folders that answer slowly but do answer.</summary>
    public TimeSpan EntryDelay { get; set; }

    /// <summary>Full paths of the folders read so far, in order.</summary>
    public List<string> Read { get; } = [];

    public int Calls { get { lock (_gate) return Read.Count; } }

    public int CallsFor(string relative) { string full = PathOf(relative); lock (_gate) return Read.Count(p => p == full); }

    public void ClearCalls() { lock (_gate) Read.Clear(); }

    public string PathOf(string relative) =>
        relative.Length == 0 ? Root : Path.Join(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Adds folders ("a/b/") and files ("a/b/c.txt"), with their parents.</summary>
    public MemoryArchive Add(params string[] paths)
    {
        lock (_gate)
        {
            foreach (var path in paths)
            {
                bool folder = path.EndsWith('/');
                var parts = path.TrimEnd('/').Split('/');
                var node = _root;
                for (int i = 0; i < parts.Length; i++)
                {
                    bool dir = folder || i < parts.Length - 1;
                    if (!node.Children.TryGetValue(parts[i], out var child)) node.Children[parts[i]] = child = new Node(dir);
                    node = child;
                }
            }
        }
        return this;
    }

    public MemoryArchive AddLink(string path)
    {
        Add(path.TrimEnd('/') + "/");
        lock (_gate) Find(path.TrimEnd('/'))!.Link = true;
        return this;
    }

    /// <summary>Removes a file, or a folder with what it contains. Returns false when it is not there.</summary>
    public bool Remove(string path)
    {
        lock (_gate)
        {
            var parts = path.TrimEnd('/').Split('/');
            var parent = parts.Length == 1 ? _root : Find(string.Join('/', parts[..^1]));
            return parent is not null && parent.Children.Remove(parts[^1]);
        }
    }

    /// <summary>Moves or renames a file or a folder with what it contains. Returns false when it cannot be done.</summary>
    public bool Move(string from, string to)
    {
        lock (_gate)
        {
            var fromParts = from.TrimEnd('/').Split('/');
            var toParts = to.TrimEnd('/').Split('/');
            var source = fromParts.Length == 1 ? _root : Find(string.Join('/', fromParts[..^1]));
            var target = toParts.Length == 1 ? _root : Find(string.Join('/', toParts[..^1]));
            if (source is null || target is null || !target.Dir || target.Children.ContainsKey(toParts[^1])) return false;
            if (!source.Children.Remove(fromParts[^1], out var node)) return false;
            target.Children[toParts[^1]] = node;
            return true;
        }
    }

    public void Clear() { lock (_gate) _root.Children.Clear(); }

    /// <summary>Every path in the archive, folders with a trailing slash, sorted.</summary>
    public List<string> AllPaths()
    {
        var result = new List<string>();
        lock (_gate) Collect(_root, "", result);
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>Every folder, as a relative path without trailing slash ("" is the root).</summary>
    public List<string> AllFolders() => AllPaths().Where(p => p.EndsWith('/')).Select(p => p.TrimEnd('/')).Prepend("").ToList();

    static void Collect(Node node, string prefix, List<string> result)
    {
        foreach (var (name, child) in node.Children)
        {
            result.Add(prefix + name + (child.Dir ? "/" : ""));
            if (child.Dir && !child.Link) Collect(child, prefix + name + "/", result);
        }
    }

    Node? Find(string relative)
    {
        var node = _root;
        if (relative.Length == 0) return node;
        foreach (var part in relative.Split('/', Path.DirectorySeparatorChar))
        {
            if (part.Length == 0) continue;
            if (!node.Dir || !node.Children.TryGetValue(part, out var child)) return null;
            node = child;
        }
        return node;
    }

    public bool DirectoryExists(string path) => Mounted && Lookup(path) is { Dir: true };

    Node? Lookup(string path)
    {
        if (!path.StartsWith(Root, StringComparison.Ordinal)) return null;
        lock (_gate) return Find(path[Root.Length..]);
    }

    public IEnumerable<DirectoryItem> List(string path)
    {
        lock (_gate) Read.Add(path);
        OnList?.Invoke(path);
        ManualResetEventSlim? block;
        Func<Exception>? failure;
        lock (_gate)
        {
            Blocks.TryGetValue(path, out block);
            Failures.TryGetValue(path, out failure);
        }
        block?.Wait();
        if (failure is not null) throw failure();
        if (!Mounted) throw new DirectoryNotFoundException();
        List<DirectoryItem> items;
        lock (_gate)
        {
            var node = Find(path.StartsWith(Root, StringComparison.Ordinal) ? path[Root.Length..] : "\0");
            if (node is null || !node.Dir) throw new DirectoryNotFoundException();
            items = node.Children.Select(c => new DirectoryItem(c.Key, c.Value.Dir, c.Value.Link)).ToList();
            // The file system gives no order: the scan must not rely on one.
            for (int i = items.Count - 1; i > 0; i--)
            {
                int j = _shuffle.Next(i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
        }
        return EntryDelay > TimeSpan.Zero ? Slowly(items) : items;
    }

    IEnumerable<DirectoryItem> Slowly(List<DirectoryItem> items)
    {
        foreach (var item in items)
        {
            Thread.Sleep(EntryDelay);
            yield return item;
        }
    }

    /// <summary>
    /// The list a scan must produce for this content, computed in the simplest way, as version 0.1.0 did:
    /// folder by folder, entries sorted by name, each folder after its parent, first folders first.
    /// </summary>
    public List<string> ExpectedOrder(NameFilter? filter = null)
    {
        var result = new List<string>();
        lock (_gate)
        {
            var pending = new Stack<(Node Node, string Prefix)>();
            pending.Push((_root, ""));
            while (pending.TryPop(out var folder))
            {
                var children = folder.Node.Children.Where(c => filter is null || !filter.IsExcluded(c.Key)).ToList();
                children.Sort((a, b) =>
                {
                    int c = string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
                    return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
                });
                foreach (var child in children) result.Add(folder.Prefix + child.Key + (child.Value.Dir ? "/" : ""));
                for (int i = children.Count - 1; i >= 0; i--)
                    if (children[i].Value.Dir && !children[i].Value.Link) pending.Push((children[i].Value, folder.Prefix + children[i].Key + "/"));
            }
        }
        return result;
    }

    /// <summary>The paths of a snapshot, in its order, folders with a trailing slash.</summary>
    public static List<string> Paths(RootSnapshot snapshot)
    {
        var paths = new string[snapshot.Count];
        for (int i = 0; i < snapshot.Count; i++)
        {
            int parent = snapshot.GetParent(i);
            paths[i] = (parent < 0 ? "" : paths[parent]) + snapshot.GetName(i) + (snapshot.IsDirectory(i) ? "/" : "");
        }
        return paths.ToList();
    }

    /// <summary>Fills the archive with a made-up tree, and returns it.</summary>
    public MemoryArchive Randomize(Random random, int entries)
    {
        string[] words = ["Rossi", "Bianchi", "Verdi", "contratti", "Fatture", "2024", "2025", "nota", "piano", "rosa", "Écru", "zeta"];
        var folders = new List<string> { "" };
        for (int i = 0; i < entries; i++)
        {
            string parent = folders[random.Next(folders.Count)];
            string name = words[random.Next(words.Length)] + (random.Next(3) == 0 ? "" : " " + random.Next(40));
            if (random.Next(3) == 0)
            {
                Add(parent + name + "/");
                if (!folders.Contains(parent + name + "/")) folders.Add(parent + name + "/");
            }
            else
            {
                Add(parent + name + ".pdf");
            }
        }
        return this;
    }
}
