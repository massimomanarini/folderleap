namespace FolderLeap.Core;

/// <summary>
/// The names found under one root while they are being collected or changed: a tree that can grow one
/// folder at a time, in any order, and can be turned into a <see cref="RootSnapshot"/> at any moment.
///
/// The order of a snapshot depends only on what the tree contains, never on the order in which the folders
/// were read: all the entries of a folder together, sorted by name, each folder after its parent. So a walk
/// by levels, a walk resumed after an interruption and a change to one folder all give exactly the list
/// that one uninterrupted scan of the same content gives.
///
/// Not thread-safe: the owner serializes access.
/// </summary>
public sealed class FolderTree
{
    const byte DirFlag = 1, LinkFlag = 2, PendingFlag = 4, CarriedFlag = 8, DeadFlag = 16, SkippedFlag = 32;

    /// <summary>The order of entries inside a folder. A total order: only identical names compare equal.</summary>
    public static readonly Comparison<DirectoryItem> ByName = static (a, b) => CompareNames(a.Name, b.Name);

    readonly List<string> _names = [""];
    readonly List<int> _parents = [-1];
    readonly List<byte> _flags = [DirFlag | PendingFlag];
    readonly List<int[]?> _children = [null];
    int _live;

    public const byte UnreadPending = 1, UnreadSkipped = 2;

    /// <summary>The root folder. It is not an entry: <see cref="Count"/> does not include it.</summary>
    public const int Root = 0;

    /// <summary>Entries currently in the tree.</summary>
    public int Count => _live;

    public static int CompareNames(string a, string b)
    {
        int c = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : string.CompareOrdinal(a, b);
    }

    public bool IsDirectory(int node) => (_flags[node] & DirFlag) != 0;

    /// <summary>A folder whose content has not been read yet.</summary>
    public bool IsPending(int node) => (_flags[node] & PendingFlag) != 0;

    /// <summary>A folder whose content was copied from an older index because it could not be read.</summary>
    public bool IsCarried(int node) => (_flags[node] & CarriedFlag) != 0;

    /// <summary>A folder that could not be read and of which nothing is known: to be tried again.</summary>
    public bool IsSkipped(int node) => (_flags[node] & SkippedFlag) != 0;

    /// <summary>An entry that was removed from the tree; its number is never used again.</summary>
    public bool IsDead(int node) => (_flags[node] & DeadFlag) != 0;

    public int ParentOf(int node) => _parents[node];

    public string NameOf(int node) => _names[node];

    public int ChildCount(int node) => _children[node]?.Length ?? 0;

    public ReadOnlySpan<int> ChildrenOf(int node) => _children[node];

    /// <summary>Levels below the root: 0 for the root, 1 for what is directly inside it.</summary>
    public int DepthOf(int node)
    {
        int depth = 0;
        for (int p = _parents[node]; p >= 0; p = _parents[p]) depth++;
        return depth;
    }

    public string FullPath(string rootPath, int node)
    {
        if (node == Root) return rootPath;
        var parts = new List<string>();
        for (int e = node; e > Root; e = _parents[e]) parts.Add(_names[e]);
        parts.Reverse();
        return Path.Join(rootPath, string.Join(Path.DirectorySeparatorChar, parts));
    }

    /// <summary>
    /// The folder reached from the root by following <paramref name="names"/> as far as the tree knows them:
    /// the folder itself, or else the closest known folder above it. Names are matched exactly first and
    /// then ignoring case, as Windows does.
    /// </summary>
    public int FindClosestFolder(IReadOnlyList<string> names)
    {
        int current = Root;
        foreach (var name in names)
        {
            int next = -1;
            var children = _children[current];
            if (children is null) break;
            foreach (int child in children)
                if (string.Equals(_names[child], name, StringComparison.Ordinal)) { next = child; break; }
            if (next < 0)
                foreach (int child in children)
                    if (string.Equals(_names[child], name, StringComparison.OrdinalIgnoreCase)) { next = child; break; }
            if (next < 0 || !IsDirectory(next)) break;
            current = next;
        }
        return current;
    }

    /// <summary>
    /// Replaces what a folder contains with a fresh listing. An entry that is still there keeps everything
    /// already known below it; a new folder is added as "not read yet"; an entry that is gone is removed
    /// with all it contained.
    /// </summary>
    /// <param name="sortedItems">The listing, sorted with <see cref="ByName"/> and without repeated names.</param>
    /// <param name="toWalk">Receives the folders whose content must now be read.</param>
    /// <returns>How many entries were added and removed, everything below a removed folder included.</returns>
    public (int Added, int Removed) SetChildren(int folder, List<DirectoryItem> sortedItems, List<int>? toWalk = null)
    {
        if (!IsDirectory(folder) || IsDead(folder)) throw new ArgumentException("Not a folder of this tree.", nameof(folder));
        var old = _children[folder] ?? [];
        var result = sortedItems.Count == 0 ? null : new int[sortedItems.Count];
        int added = 0, removed = 0, o = 0;
        for (int n = 0; n < sortedItems.Count; n++)
        {
            var item = sortedItems[n];
            if (n > 0 && CompareNames(sortedItems[n - 1].Name, item.Name) >= 0)
                throw new ArgumentException("The listing must be sorted and without repeated names.", nameof(sortedItems));
            while (o < old.Length && CompareNames(_names[old[o]], item.Name) < 0) removed += Remove(old[o++]);
            if (o < old.Length && CompareNames(_names[old[o]], item.Name) == 0)
            {
                int kept = old[o++];
                if (IsDirectory(kept) == item.IsDirectory)
                {
                    result![n] = kept;
                    // Content that came from an older index is read again as soon as its folder answers.
                    if (IsCarried(kept) && !item.IsLink)
                    {
                        _flags[kept] |= PendingFlag;
                        toWalk?.Add(kept);
                    }
                    continue;
                }
                removed += Remove(kept);        // a file became a folder or the other way round
            }
            bool walk = item.IsDirectory && !item.IsLink;
            int id = _names.Count;
            _names.Add(item.Name);
            _parents.Add(folder);
            _flags.Add((byte)((item.IsDirectory ? DirFlag : 0) | (item.IsLink ? LinkFlag : 0) | (walk ? PendingFlag : 0)));
            _children.Add(null);
            _live++;
            added++;
            result![n] = id;
            if (walk) toWalk?.Add(id);
        }
        while (o < old.Length) removed += Remove(old[o++]);
        _children[folder] = result;
        _flags[folder] &= unchecked((byte)~(PendingFlag | CarriedFlag | SkippedFlag));
        return (added, removed);
    }

    /// <summary>
    /// Marks a folder as read without changing what is known inside it: used when it cannot be read
    /// and the walk has to go on.
    /// </summary>
    public void LeaveAsItIs(int folder) => _flags[folder] &= unchecked((byte)~PendingFlag);

    /// <summary>As <see cref="LeaveAsItIs"/>, and remembers that the folder was never read.</summary>
    public void Skip(int folder) => _flags[folder] = (byte)((_flags[folder] | SkippedFlag) & ~PendingFlag);

    /// <summary>Folders that were skipped and never read.</summary>
    public List<int> SkippedFolders()
    {
        var result = new List<int>();
        for (int node = 1; node < _flags.Count; node++)
            if ((_flags[node] & (SkippedFlag | DeadFlag)) == SkippedFlag) result.Add(node);
        return result;
    }

    /// <summary>
    /// Copies what an older index had inside the folder with the same path. Returns false when that
    /// index does not know the folder. The copied folders are not read again by this walk.
    /// </summary>
    public bool CarryOver(int folder, RootSnapshot previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        var path = new List<string>();
        for (int e = folder; e > Root; e = _parents[e]) path.Add(_names[e]);
        path.Reverse();
        int oldId = previous.Find(path);
        if (oldId == -2 || (oldId >= 0 && !previous.IsDirectory(oldId))) return false;

        var pending = new Stack<(int OldId, int NewId)>();
        pending.Push((oldId, folder));
        var ids = new List<int>();
        while (pending.TryPop(out var pair))
        {
            ids.Clear();
            foreach (int child in previous.Children(pair.OldId))
            {
                int id = _names.Count;
                bool dir = previous.IsDirectory(child);
                _names.Add(previous.GetName(child));
                _parents.Add(pair.NewId);
                _flags.Add(dir ? (byte)(DirFlag | CarriedFlag) : (byte)0);
                _children.Add(null);
                _live++;
                ids.Add(id);
                if (dir) pending.Push((child, id));
            }
            _children[pair.NewId] = ids.Count == 0 ? null : ids.ToArray();
        }
        _flags[folder] = (byte)((_flags[folder] | CarriedFlag) & ~PendingFlag);
        return true;
    }

    /// <summary>Folders not read yet, the ones closest to the root first.</summary>
    public List<int> PendingByLevel()
    {
        var result = new List<int>();
        var level = new List<int> { Root };
        var next = new List<int>();
        while (level.Count > 0)
        {
            next.Clear();
            foreach (int folder in level)
            {
                if (IsPending(folder)) result.Add(folder);
                var children = _children[folder];
                if (children is null) continue;
                foreach (int child in children)
                    if (IsDirectory(child)) next.Add(child);
            }
            (level, next) = (next, level);
        }
        return result;
    }

    /// <summary>
    /// The tree as a list in the standard order. <paramref name="unread"/> marks the folders whose content
    /// has not been read (<see cref="UnreadPending"/>: still to read; <see cref="UnreadSkipped"/>: tried
    /// without success). It is null when there are none of the first kind and none of the second.
    /// </summary>
    public RootSnapshot ToSnapshot(string rootPath, DateTime scannedAtUtc, out byte[]? unread)
    {
        var names = new string[_live];
        var parents = new int[_live];
        var isDir = new bool[_live];
        byte[]? notRead = null;
        int count = 0;
        var stack = new Stack<(int Node, int NewId)>();
        var subfolders = new List<(int Node, int NewId)>();
        stack.Push((Root, -1));
        while (stack.TryPop(out var folder))
        {
            var children = _children[folder.Node];
            if (children is null) continue;
            subfolders.Clear();
            foreach (int child in children)
            {
                int id = count++;
                names[id] = _names[child];
                parents[id] = folder.NewId;
                bool dir = IsDirectory(child);
                isDir[id] = dir;
                if (!dir) continue;
                if (IsPending(child)) (notRead ??= new byte[_live])[id] = UnreadPending;
                else if (IsSkipped(child)) (notRead ??= new byte[_live])[id] = UnreadSkipped;
                if (_children[child] is not null) subfolders.Add((child, id));
            }
            for (int i = subfolders.Count - 1; i >= 0; i--) stack.Push(subfolders[i]);
        }
        if (count != _live) throw new InvalidOperationException("The tree is inconsistent.");
        unread = notRead;
        return new RootSnapshot(rootPath, scannedAtUtc, names, parents, isDir);
    }

    /// <summary>
    /// A tree with the entries of a snapshot. <paramref name="unread"/> is what <see cref="ToSnapshot"/>
    /// gave with it (same length as the snapshot), or null for a complete snapshot.
    /// </summary>
    public static FolderTree FromSnapshot(RootSnapshot snapshot, byte[]? unread = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (unread is not null && unread.Length != snapshot.Count) throw new ArgumentException("Wrong length.", nameof(unread));
        var tree = new FolderTree();
        int count = snapshot.Count;
        tree._names.Capacity = tree._parents.Capacity = tree._flags.Capacity = tree._children.Capacity = count + 1;
        var childCounts = new int[count + 1];
        for (int i = 0; i < count; i++)
        {
            int parent = snapshot.GetParent(i);
            bool dir = snapshot.IsDirectory(i);
            tree._names.Add(snapshot.GetName(i));
            tree._parents.Add(parent + 1);
            byte mark = dir && unread is not null ? unread[i] : (byte)0;
            tree._flags.Add((byte)((dir ? DirFlag : 0) | (mark == UnreadPending ? PendingFlag : mark == UnreadSkipped ? SkippedFlag : 0)));
            tree._children.Add(null);
            childCounts[parent + 1]++;
        }
        for (int node = 0; node <= count; node++)
            if (childCounts[node] > 0) tree._children[node] = new int[childCounts[node]];
        Array.Clear(childCounts);
        for (int i = 0; i < count; i++)
        {
            int parent = snapshot.GetParent(i) + 1;
            tree._children[parent]![childCounts[parent]++] = i + 1;
        }
        // A list written by this program is already in order; one that is not is put in order here.
        for (int node = 0; node <= count; node++)
        {
            var children = tree._children[node];
            if (children is null) continue;
            for (int i = 1; i < children.Length; i++)
            {
                int c = CompareNames(tree._names[children[i - 1]], tree._names[children[i]]);
                if (c < 0) continue;
                if (c == 0) throw new ArgumentException("Two entries of a folder have the same name.", nameof(snapshot));
                Array.Sort(children, (a, b) => CompareNames(tree._names[a], tree._names[b]));
                for (int k = 1; k < children.Length; k++)
                    if (CompareNames(tree._names[children[k - 1]], tree._names[children[k]]) == 0)
                        throw new ArgumentException("Two entries of a folder have the same name.", nameof(snapshot));
                break;
            }
        }
        tree._flags[Root] = DirFlag;
        tree._live = count;
        return tree;
    }

    /// <summary>Detaches an entry and everything below it. Returns how many entries went away.</summary>
    int Remove(int node)
    {
        int removed = 0;
        var stack = new Stack<int>();
        stack.Push(node);
        while (stack.TryPop(out int current))
        {
            removed++;
            _flags[current] |= DeadFlag;
            var children = _children[current];
            if (children is null) continue;
            foreach (int child in children) stack.Push(child);
            _children[current] = null;
        }
        _live -= removed;
        return removed;
    }
}
