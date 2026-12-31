namespace FolderLeap.Core;

/// <summary>One entry inside a folder of an <see cref="ArchiveIndex"/>.</summary>
/// <param name="Folder">For a folder, the number the index knows it by; -1 for a file.</param>
public readonly record struct IndexChild(string Name, bool IsDirectory, int Folder);

/// <summary>One entry of the new content of a folder: see <see cref="FolderChange"/>.</summary>
public sealed class ChangeItem(string name, bool isDirectory)
{
    public string Name { get; } = name;

    public bool IsDirectory { get; } = isDirectory;

    /// <summary>A folder that was already there and stays, with all it contains: its number in the index. -1 for anything new.</summary>
    public int KeptFolder { get; init; } = -1;

    /// <summary>For a new folder, what it contains. Null or empty: nothing.</summary>
    public List<ChangeItem>? Children { get; init; }
}

/// <summary>
/// The complete new content of one folder of an index: every entry directly inside it, sorted by name
/// (<see cref="FolderTree.CompareNames"/>). Subfolders that stay are named by their number; everything else
/// is new.
/// </summary>
public sealed record FolderChange(int Folder, List<ChangeItem> Items);

/// <summary>The content of a changed folder as it is written to disk: see <see cref="ChangesFile"/>.</summary>
/// <param name="Path">Names from the archive folder down to this folder; empty for the archive folder itself.</param>
/// <param name="IsNew">The folder is not in the large part of the index.</param>
public sealed record SavedListing(string[] Path, bool IsNew, List<SavedItem> Items);

/// <param name="Kept">A folder of the large part of the index that is still there.</param>
public readonly record struct SavedItem(string Name, bool IsDirectory, bool Kept);

/// <summary>
/// Everything known under one archive, ready to be searched. Immutable.
///
/// It has two parts. The large part (<see cref="BaseIndex"/>) is built once and not touched again. The
/// small part holds what changed since: for every folder that was read again and found different, its
/// complete new content, and for every new folder its content. A search looks at both: in the large part
/// it skips the branches that are gone and the files of the folders that were read again, and then adds
/// what the small part lists. <see cref="Apply"/> gives a new index that shares the large part, so the
/// cost of a change depends on what changed and not on the size of the archive; <see cref="Merged"/>
/// puts the two parts together into a new large part, and is called rarely.
///
/// Results never depend on which part an entry is in: their order is the one a complete scan gives
/// (the entries of a folder together and sorted by name, each folder after its parent), and it is
/// worked out from the names alone.
///
/// The archive folder itself is entry 0 and folder 0; its name is the label of the archive.
/// </summary>
public sealed class ArchiveIndex
{
    /// <summary>The content of one folder in the small part.</summary>
    sealed class Listing
    {
        public required int Folder;             // below the folder count of the large part: a folder of that part
        public required int Depth;
        public required string[] Path;          // names below the archive folder
        public required int[] ChildFolder;      // per entry: the number of a new folder, or -1 for a file
        public required ulong[] Sig;
        public required ulong FileUnion;        // characters of the names of the files listed here
        public required bool HasNewFolders;
        public required int[] NormStart, OrigStart;
        public required byte[] Norm, Orig;
        public required int[] Kept;             // folders of the large part still inside this one, ascending
        public required int[] Order;            // all the children in order: >= 0 an entry, < 0 the complement of a kept folder
        public required int[] GoneFrom, GoneTo; // folders of the large part that were inside and are gone, with what is below them

        public int Count => ChildFolder.Length;

        public ReadOnlySpan<byte> Normalized(int entry) => Norm.AsSpan(NormStart[entry], NormStart[entry + 1] - NormStart[entry]);

        public ReadOnlySpan<byte> Original(int entry) => Orig.AsSpan(OrigStart[entry], OrigStart[entry + 1] - OrigStart[entry]);
    }

    /// <summary>The archive folder itself.</summary>
    public const int RootFolder = 0;

    readonly BaseIndex _base;
    readonly Dictionary<int, Listing> _listings;        // by folder number
    readonly Listing[] _order;                          // the same listings, in the order of a complete scan
    readonly int[] _offsets;                            // entries of _order[i]: _offsets[i] .. _offsets[i + 1] - 1
    readonly Dictionary<int, int> _slot;                // folder number -> place in _order
    readonly Dictionary<int, int> _newFolderEntry;      // number of a new folder -> its entry id
    readonly BaseIndex.Skips _skips;
    readonly int _nextFolder;
    readonly int _baseEntries;
    Dictionary<string, int>? _vocabularyChange;

    /// <param name="previousOrder">
    /// The listings of the index this one is made from, in order: the ones still in use keep their places,
    /// so only the new ones have to be sorted.
    /// </param>
    ArchiveIndex(BaseIndex index, Dictionary<int, Listing> listings, int nextFolder, Listing[]? previousOrder = null)
    {
        _base = index;
        _baseEntries = index.Count;
        _nextFolder = nextFolder;
        _listings = listings;
        _order = InOrder(listings, previousOrder ?? []);
        _offsets = new int[_order.Length + 1];
        _slot = new Dictionary<int, int>(_order.Length);
        _newFolderEntry = [];
        var goneFrom = new List<int>();
        var goneTo = new List<int>();
        var replaced = new List<int>();
        long gone = 0, hidden = 0;
        for (int i = 0; i < _order.Length; i++)
        {
            var listing = _order[i];
            _slot[listing.Folder] = i;
            _offsets[i + 1] = _offsets[i] + listing.Count;
            for (int e = 0; e < listing.Count; e++)
                if (listing.ChildFolder[e] >= 0) _newFolderEntry[listing.ChildFolder[e]] = _baseEntries + _offsets[i] + e;
            if (listing.Folder >= index.FolderCount) continue;
            replaced.Add(listing.Folder);
            hidden += index.FileCountOf(listing.Folder);
            for (int g = 0; g < listing.GoneFrom.Length; g++)
            {
                goneFrom.Add(listing.GoneFrom[g]);
                goneTo.Add(listing.GoneTo[g]);
                gone += listing.GoneTo[g] - listing.GoneFrom[g];
                gone += index.FirstFile(listing.GoneTo[g]) - index.FirstFile(listing.GoneFrom[g]);
            }
        }
        // Listings come in the order of a scan, which for folders of the large part is their numbering.
        var from = goneFrom.ToArray();
        var to = goneTo.ToArray();
        Array.Sort(from, to);
        _skips = _order.Length == 0 ? BaseIndex.Skips.None : new BaseIndex.Skips(from, to, [.. replaced]);
        Count = (int)(_baseEntries - 1 - gone - hidden + _offsets[^1]);
        PendingChanges = (int)Math.Min(int.MaxValue, gone + hidden + _offsets[^1]);
    }

    static Listing[] InOrder(Dictionary<int, Listing> listings, Listing[] previousOrder)
    {
        var stay = new List<Listing>(Math.Min(previousOrder.Length, listings.Count));
        var seen = new HashSet<Listing>(ReferenceEqualityComparer.Instance);
        foreach (var listing in previousOrder)
            if (listings.TryGetValue(listing.Folder, out var now) && ReferenceEquals(now, listing) && seen.Add(listing)) stay.Add(listing);
        var arrived = new List<Listing>(listings.Count - stay.Count);
        foreach (var listing in listings.Values)
            if (!seen.Contains(listing)) arrived.Add(listing);
        arrived.Sort(static (a, b) => ComparePaths(a.Path, b.Path));
        var order = new Listing[listings.Count];
        int s = 0, n = 0, o = 0;
        while (s < stay.Count && n < arrived.Count)
            order[o++] = ComparePaths(stay[s].Path, arrived[n].Path) <= 0 ? stay[s++] : arrived[n++];
        while (s < stay.Count) order[o++] = stay[s++];
        while (n < arrived.Count) order[o++] = arrived[n++];
        return order;
    }

    /// <summary>An index with the archive folder alone.</summary>
    public static ArchiveIndex Empty(string label)
    {
        var builder = new BaseBuilder();
        builder.Add(label, -1, true);
        return new ArchiveIndex(builder.Build(), [], 1);
    }

    /// <summary>
    /// Builds the index of a complete list. The list must be in the order of a scan, as
    /// <see cref="FolderTree.ToSnapshot"/> gives it; one that is not is put in order first.
    /// </summary>
    public static ArchiveIndex FromSnapshot(string label, RootSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);
        ArgumentNullException.ThrowIfNull(snapshot);
        TextNormalizer.EnsureSupported();
        if (!snapshot.IsInScanOrder()) snapshot = FolderTree.FromSnapshot(snapshot).ToSnapshot(snapshot.RootPath, snapshot.ScannedAtUtc, out _);
        long text = 0;
        for (int i = 0; i < snapshot.Count; i++) text += snapshot.GetName(i).Length;
        var builder = new BaseBuilder(snapshot.Count + 1, text + label.Length);
        builder.Add(label, -1, true);
        for (int i = 0; i < snapshot.Count; i++) builder.Add(snapshot.GetName(i), snapshot.GetParent(i) + 1, snapshot.IsDirectory(i));
        var index = builder.Build();
        return new ArchiveIndex(index, [], index.FolderCount);
    }

    /// <summary>The index of what was added to a builder: the archive folder first, then everything in the order of a scan.</summary>
    internal static ArchiveIndex FromBuilder(BaseBuilder builder)
    {
        var index = builder.Build();
        return new ArchiveIndex(index, [], index.FolderCount);
    }

    /// <summary>Entries under the archive folder, which is not counted.</summary>
    public int Count { get; }

    /// <summary>Size of the small part: entries listed there, plus entries of the large part that it hides.</summary>
    public int PendingChanges { get; }

    /// <summary>Folders whose content is held in the small part.</summary>
    public int ChangedFolders => _order.Length;

    /// <summary>One more than the highest entry id.</summary>
    public int IdLimit => _baseEntries + _offsets[^1];

    /// <summary>Bytes of name text held, in both parts.</summary>
    public long TextBytes
    {
        get
        {
            long bytes = _base.TextBytes;
            foreach (var listing in _order) bytes += listing.NormStart[^1] + listing.OrigStart[^1];
            return bytes;
        }
    }

    public string Label => _base.NameOf(0);

    // ---- entries by id ---------------------------------------------------------------------------

    (Listing Listing, int Entry) InSmallPart(int id)
    {
        int offset = id - _baseEntries;
        if (offset < 0 || offset >= _offsets[^1]) throw new ArgumentOutOfRangeException(nameof(id));
        int lo = 0, hi = _order.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >>> 1;
            if (_offsets[mid] <= offset) lo = mid;
            else hi = mid - 1;
        }
        // Listings without entries share their offset with the next one: the search above ends on the last of them.
        return (_order[lo], offset - _offsets[lo]);
    }

    void CheckId(int id)
    {
        if ((uint)id >= (uint)IdLimit) throw new ArgumentOutOfRangeException(nameof(id));
    }

    ReadOnlySpan<byte> OriginalBytes(int id)
    {
        if (id < _baseEntries) return _base.OriginalBytes(id);
        var (listing, entry) = InSmallPart(id);
        return listing.Original(entry);
    }

    ReadOnlySpan<byte> NormalizedBytes(int id)
    {
        if (id < _baseEntries) return _base.NormalizedBytes(id);
        var (listing, entry) = InSmallPart(id);
        return listing.Normalized(entry);
    }

    ulong SignatureOf(int id)
    {
        if (id < _baseEntries) return _base.SignatureOf(id);
        var (listing, entry) = InSmallPart(id);
        return listing.Sig[entry];
    }

    public string GetName(int id)
    {
        CheckId(id);
        return EntryText.Decode(OriginalBytes(id));
    }

    public bool IsDirectory(int id)
    {
        CheckId(id);
        if (id < _baseEntries) return _base.IsFolder(id);
        var (listing, entry) = InSmallPart(id);
        return listing.ChildFolder[entry] >= 0;
    }

    /// <summary>The entry id of a folder given its number.</summary>
    int EntryOfFolder(int folder) => folder < _base.FolderCount ? folder : _newFolderEntry[folder];

    /// <summary>The number of the folder that contains an entry; -1 for the archive folder.</summary>
    int FolderOf(int id) => id < _baseEntries ? _base.ParentOf(id) : InSmallPart(id).Listing.Folder;

    /// <summary>The entry that contains this one, or -1 for the archive folder itself.</summary>
    public int GetParent(int id)
    {
        CheckId(id);
        int folder = FolderOf(id);
        return folder < 0 ? -1 : EntryOfFolder(folder);
    }

    /// <summary>Names from just below the archive folder down to the entry; empty for the archive folder itself.</summary>
    public List<string> RelativeNames(int id)
    {
        CheckId(id);
        var names = new List<string>();
        for (int e = id, parent = GetParent(e); parent >= 0; e = parent, parent = GetParent(e)) names.Add(GetName(e));
        names.Reverse();
        return names;
    }

    public string RelativePathOf(int id, char separator = '\\') => string.Join(separator, RelativeNames(id));

    // ---- folders by number -------------------------------------------------------------------------

    string[] PathOfFolder(int folder)
    {
        if (_listings.TryGetValue(folder, out var listing)) return listing.Path;
        if (folder >= _base.FolderCount) return [.. RelativeNames(EntryOfFolder(folder))];
        var names = new List<string>();
        for (int d = folder; _base.ParentOfFolder(d) >= 0; d = _base.ParentOfFolder(d)) names.Add(_base.NameOf(d));
        names.Reverse();
        return [.. names];
    }

    /// <summary>The children of a folder in order, as (entry id, folder number or -1).</summary>
    void ChildrenInOrder(int folder, List<(int Id, int Folder)> into)
    {
        into.Clear();
        if (_listings.TryGetValue(folder, out var listing))
        {
            int first = _baseEntries + _offsets[_slot[folder]];
            foreach (int o in listing.Order)
            {
                if (o >= 0) into.Add((first + o, listing.ChildFolder[o]));
                else into.Add((~o, ~o));
            }
            return;
        }
        if (folder >= _base.FolderCount) return;       // a new folder nothing is known about
        int file = _base.FirstFile(folder), lastFile = file + _base.FileCountOf(folder), files = _base.FolderCount;
        int inner = folder + 1, end = _base.EndOfFolder(folder);
        while (inner < end || file < lastFile)
        {
            bool takeFolder = file >= lastFile || (inner < end && _base.PositionOf(inner) < _base.PositionOf(files + file));
            if (takeFolder)
            {
                into.Add((inner, inner));
                inner = _base.EndOfFolder(inner);
            }
            else
            {
                into.Add((files + file++, -1));
            }
        }
    }

    /// <summary>The content of a folder, in order.</summary>
    public void ListChildren(int folder, List<IndexChild> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var ids = new List<(int Id, int Folder)>();
        ChildrenInOrder(folder, ids);
        into.Clear();
        foreach (var (id, child) in ids) into.Add(new IndexChild(EntryText.Decode(OriginalBytes(id)), child >= 0, child));
    }

    public bool HasChildren(int folder)
    {
        if (_listings.TryGetValue(folder, out var listing)) return listing.Order.Length > 0;
        if (folder >= _base.FolderCount) return false;
        return _base.EndOfFolder(folder) > folder + 1 || _base.FileCountOf(folder) > 0;
    }

    /// <summary>How many entries there are below a folder, at any depth.</summary>
    public int CountBelow(int folder)
    {
        if (folder < _base.FolderCount && !_listings.ContainsKey(folder))
        {
            int end = _base.EndOfFolder(folder);
            int at = Array.BinarySearch(_skips.ReplacedFolders, folder);
            if (at < 0) at = ~at;
            if (at >= _skips.ReplacedFolders.Length || _skips.ReplacedFolders[at] >= end)
                return end - folder - 1 + _base.FirstFile(end) - _base.FirstFile(folder);      // nothing changed in there
        }
        var children = new List<(int Id, int Folder)>();
        ChildrenInOrder(folder, children);
        int count = children.Count;
        foreach (var (_, child) in children)
            if (child >= 0) count += CountBelow(child);
        return count;
    }

    /// <summary>
    /// The folder with this name directly inside <paramref name="folder"/>, or -1. The name is matched
    /// exactly first and then ignoring case, as Windows does. The children of a folder are in order, so
    /// the one wanted is found by halving, without looking at them all and without making strings.
    /// </summary>
    public int FindChildFolder(int folder, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Span<char> buffer = stackalloc char[256];
        if (_listings.TryGetValue(folder, out var listing))
        {
            var order = listing.Order;
            int low = 0, high = order.Length;
            while (low < high)
            {
                int mid = (low + high) >>> 1;
                if (FolderTree.CompareNames(Text(Bytes(listing, order[mid]), buffer), name) < 0) low = mid + 1;
                else high = mid;
            }
            // Names that differ only by case are next to each other: the exact one if it is a folder, else the first folder among them.
            if (low < order.Length && ChildOf(listing, order[low]) is >= 0 and var exact && EntryText.Equals(Bytes(listing, order[low]), name)) return exact;
            while (low > 0 && Text(Bytes(listing, order[low - 1]), buffer).Equals(name, StringComparison.OrdinalIgnoreCase)) low--;
            for (; low < order.Length && Text(Bytes(listing, order[low]), buffer).Equals(name, StringComparison.OrdinalIgnoreCase); low++)
                if (ChildOf(listing, order[low]) >= 0) return ChildOf(listing, order[low]);
            return -1;
        }
        if (folder >= _base.FolderCount) return -1;
        var folders = _base.Subfolders(folder);
        int lo = 0, hi = folders.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (FolderTree.CompareNames(Text(_base.OriginalBytes(folders[mid]), buffer), name) < 0) lo = mid + 1;
            else hi = mid;
        }
        if (lo < folders.Length && EntryText.Equals(_base.OriginalBytes(folders[lo]), name)) return folders[lo];
        while (lo > 0 && Text(_base.OriginalBytes(folders[lo - 1]), buffer).Equals(name, StringComparison.OrdinalIgnoreCase)) lo--;
        return lo < folders.Length && Text(_base.OriginalBytes(folders[lo]), buffer).Equals(name, StringComparison.OrdinalIgnoreCase) ? folders[lo] : -1;

        static int ChildOf(Listing listing, int o) => o >= 0 ? listing.ChildFolder[o] : ~o;
    }

    ReadOnlySpan<byte> Bytes(Listing listing, int o) => o >= 0 ? listing.Original(o) : _base.OriginalBytes(~o);

    /// <summary>A stored name as characters, in <paramref name="buffer"/> when it fits.</summary>
    static ReadOnlySpan<char> Text(ReadOnlySpan<byte> bytes, Span<char> buffer)
    {
        if (bytes.Length > buffer.Length) buffer = new char[bytes.Length];
        return buffer[..EntryText.Decode(bytes, buffer)];
    }

    /// <summary>
    /// The folder reached from the archive folder by following <paramref name="names"/> exactly, or -2 when
    /// one of them is not a folder of the index. An empty list is the archive folder.
    /// </summary>
    public int FindFolder(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        int current = RootFolder;
        foreach (var name in names)
        {
            int next = FindChildFolder(current, name);
            if (next < 0 || !EntryText.Equals(OriginalBytes(EntryOfFolder(next)), name)) return -2;
            current = next;
        }
        return current;
    }

    public string NameOfFolder(int folder) => EntryText.Decode(OriginalBytes(EntryOfFolder(folder)));

    /// <summary>
    /// The id of the entry reached from the archive folder by following <paramref name="names"/> exactly,
    /// or -1 when it is not in the index. An empty list is the archive folder.
    /// </summary>
    public int FindEntry(IReadOnlyList<string> names, bool isDirectory)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0) return isDirectory ? 0 : -1;
        int folder = FindFolder([.. names.Take(names.Count - 1)]);
        if (folder < 0) return -1;
        string name = names[^1];
        if (isDirectory)
        {
            int found = FindChildFolder(folder, name);
            return found >= 0 && EntryText.Equals(OriginalBytes(EntryOfFolder(found)), name) ? EntryOfFolder(found) : -1;
        }
        var children = new List<(int Id, int Folder)>();
        ChildrenInOrder(folder, children);
        foreach (var (id, child) in children)
            if (child < 0 && EntryText.Equals(OriginalBytes(id), name)) return id;
        return -1;
    }

    // ---- the whole content, in the order of a scan -------------------------------------------------

    /// <summary>
    /// Calls <paramref name="visit"/> for every entry in the order of a complete scan, with the place of the
    /// entry in that order (the archive folder is 0) and the place of the folder that contains it. Stops
    /// when the call returns false.
    /// </summary>
    bool Enumerate(Func<int, int, int, bool> visit)
    {
        if (!visit(0, 0, -1)) return false;
        var pending = new Stack<(int Folder, int Place)>();
        var children = new List<(int Id, int Folder)>();
        var inner = new List<(int Folder, int Place)>();
        pending.Push((RootFolder, 0));
        int place = 1;
        while (pending.TryPop(out var folder))
        {
            ChildrenInOrder(folder.Folder, children);
            inner.Clear();
            foreach (var (id, child) in children)
            {
                int at = place++;
                if (!visit(id, at, folder.Place)) return false;
                if (child >= 0 && HasChildren(child)) inner.Add((child, at));
            }
            for (int i = inner.Count - 1; i >= 0; i--) pending.Push(inner[i]);
        }
        return true;
    }

    /// <summary>The same content with the two parts put together: nothing is left in the small part.</summary>
    public ArchiveIndex Merged()
    {
        if (_order.Length == 0) return this;
        long original = _base.OriginalTextBytes, normalized = _base.NormalizedTextBytes;
        foreach (var listing in _order)
        {
            original += listing.OrigStart[^1];
            normalized += listing.NormStart[^1];
        }
        var builder = new BaseBuilder(Count + 1, original, normalized);
        Enumerate((id, _, parent) =>
        {
            builder.Add(OriginalBytes(id), NormalizedBytes(id), SignatureOf(id), parent, IsDirectoryFast(id));
            return true;
        });
        var index = builder.Build();
        return new ArchiveIndex(index, [], index.FolderCount);
    }

    bool IsDirectoryFast(int id) => id < _baseEntries ? _base.IsFolder(id) : IsDirectory(id);

    internal delegate void EntryVisitor(int parent, bool isDirectory, ReadOnlySpan<char> name);

    /// <summary>Every entry in the order of a scan, as <see cref="ToSnapshot"/> lists them, without making strings.</summary>
    internal void ForEachEntry(EntryVisitor visit)
    {
        var buffer = new char[512];
        Enumerate((id, place, parent) =>
        {
            if (place == 0) return true;
            var bytes = OriginalBytes(id);
            if (bytes.Length > buffer.Length) buffer = new char[bytes.Length];
            visit(parent - 1, IsDirectoryFast(id), buffer.AsSpan(0, EntryText.Decode(bytes, buffer)));
            return true;
        });
    }

    /// <summary>The content as a plain list, as a complete scan would give it.</summary>
    public RootSnapshot ToSnapshot(string rootPath, DateTime scannedAtUtc)
    {
        var names = new string[Count];
        var parents = new int[Count];
        var isDir = new bool[Count];
        Enumerate((id, place, parent) =>
        {
            if (place == 0) return true;
            names[place - 1] = EntryText.Decode(OriginalBytes(id));
            parents[place - 1] = parent - 1;
            isDir[place - 1] = IsDirectoryFast(id);
            return true;
        });
        return new RootSnapshot(rootPath, scannedAtUtc, names, parents, isDir);
    }

    /// <summary>True when the index lists exactly the entries of <paramref name="snapshot"/>, in the same order.</summary>
    public bool ContentEquals(RootSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Count != Count) return false;
        return Enumerate((id, place, parent) =>
            place == 0
            || (snapshot.GetParent(place - 1) == parent - 1
                && snapshot.IsDirectory(place - 1) == IsDirectoryFast(id)
                && EntryText.Equals(OriginalBytes(id), snapshot.GetName(place - 1))));
    }

    /// <summary>
    /// The same content without the entries that <paramref name="isExcluded"/> names, and without what is
    /// below them. The function receives the names from the archive folder down to the entry and whether
    /// it is a folder. Returns this index when nothing is excluded.
    /// </summary>
    public ArchiveIndex Without(Func<IReadOnlyList<string>, bool, bool> isExcluded)
    {
        ArgumentNullException.ThrowIfNull(isExcluded);
        var builder = new BaseBuilder(Count + 1);
        builder.Add(OriginalBytes(0), NormalizedBytes(0), SignatureOf(0), -1, true);
        var path = new List<string>();
        var children = new List<(int Id, int Folder)>();
        var inner = new List<(int Folder, int Place, string[] Path)>();
        var pending = new Stack<(int Folder, int Place, string[] Path)>();
        pending.Push((RootFolder, 0, []));
        bool any = false;
        // Folder by folder in the order of a scan, so that the result is in that order too.
        while (pending.TryPop(out var next))
        {
            path.Clear();
            path.AddRange(next.Path);
            inner.Clear();
            ChildrenInOrder(next.Folder, children);
            foreach (var (id, child) in children)
            {
                path.Add(EntryText.Decode(OriginalBytes(id)));
                if (isExcluded(path, child >= 0))
                {
                    any = true;
                }
                else
                {
                    int at = builder.Add(OriginalBytes(id), NormalizedBytes(id), SignatureOf(id), next.Place, child >= 0);
                    if (child >= 0 && HasChildren(child)) inner.Add((child, at, [.. path]));
                }
                path.RemoveAt(path.Count - 1);
            }
            for (int i = inner.Count - 1; i >= 0; i--) pending.Push(inner[i]);
        }
        if (!any) return this;
        var index = builder.Build();
        return new ArchiveIndex(index, [], index.FolderCount);
    }

    // ---- searching ---------------------------------------------------------------------------------

    /// <summary>
    /// Finds the best entries, by the rules of <see cref="NameIndex.Search"/>. With equal scores the order
    /// is the one of a complete scan. Ids belong to this index.
    /// </summary>
    /// <param name="usage">Null, or the number of recent uses of some entries, by entry id.</param>
    public List<Hit> Search(string query, int max, IReadOnlyDictionary<int, int>? usage = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegative(max);
        ct.ThrowIfCancellationRequested();
        var words = NameIndex.ParseQuery(query);
        if (words.Length == 0 || max == 0) return [];
        var hits = new List<Hit>();
        foreach (var candidate in Search(new SearchQuery(words), max, usage, ct)) hits.Add(new Hit(candidate.Id, candidate.Score));
        return hits;
    }

    internal List<Candidate> Search(SearchQuery query, int max, IReadOnlyDictionary<int, int>? usage, CancellationToken ct)
    {
        int limit = Math.Min(max, Count + 1);
        UsageBoost? boost = null;
        if (usage is { Count: > 0 })
        {
            boost = new UsageBoost();
            foreach (var (id, uses) in usage)
            {
                if ((uint)id >= (uint)IdLimit) continue;
                boost.Add(id, uses, id < _baseEntries && !_base.IsFolder(id) ? _base.ParentOf(id) : -1);
            }
        }
        var top = new TopHits(limit);
        List<Candidate> large, small;
        var found = BaseIndex.RentFound(_base.FolderCount);
        try
        {
            _base.Search(query, top, found, _skips, boost, ct);
            large = top.TakeSorted();
            if (_order.Length == 0) return large;
            SearchSmallPart(query, top, found, boost, ct);
            small = top.TakeSorted();
        }
        finally
        {
            BaseIndex.ReturnFound(found);
        }
        if (small.Count == 0) return large;

        // Both lists are in order; where scores are equal the order of a scan decides, worked out from the names.
        var merged = new List<Candidate>(Math.Min(limit, large.Count + small.Count));
        var keys = new Dictionary<int, (string[] Folder, string Name)>();
        int a = 0, b = 0;
        while (merged.Count < limit && (a < large.Count || b < small.Count))
        {
            bool takeLarge;
            if (b >= small.Count) takeLarge = true;
            else if (a >= large.Count) takeLarge = false;
            else if (large[a].Score != small[b].Score) takeLarge = large[a].Score > small[b].Score;
            else takeLarge = ComparePlaces(Key(large[a].Id), Key(small[b].Id)) < 0;
            merged.Add(takeLarge ? large[a++] : small[b++]);
        }
        return merged;

        (string[] Folder, string Name) Key(int id)
        {
            if (!keys.TryGetValue(id, out var key)) keys[id] = key = PlaceKey(id);
            return key;
        }
    }

    void SearchSmallPart(SearchQuery query, TopHits top, ulong[] found, UsageBoost? usage, CancellationToken ct)
    {
        var mine = new ulong[_order.Length];        // what was found in the name of each new folder and above it
        int k = query.Count;
        ulong[] sigs = query.Sigs;
        for (int i = 0; i < _order.Length; i++)
        {
            if ((i & 0xFF) == 0) ct.ThrowIfCancellationRequested();
            var listing = _order[i];
            ulong above = listing.Folder < _base.FolderCount ? found[listing.Folder] : mine[i];
            int depth = Math.Min(listing.Depth + 1, byte.MaxValue);
            int first = _offsets[i];
            bool filesToo = true;
            if (!listing.HasNewFolders || top.Lowest != long.MinValue)
            {
                // As in the large part: the files of a folder are left out together when none of them can
                // match, or none can score enough. New folders are always looked at: the folders below
                // them need to know what their names hold.
                ulong present = (above | (above >> 1) | (above >> 2) | (above >> 3)) & query.AllWords;
                ulong need = 0;
                bool any = false;
                for (int t = 0; t < k; t++)
                {
                    if (((present >> (t * SearchQuery.BitsPerWord)) & 1) == 0) need |= sigs[t];
                    any |= (sigs[t] & ~listing.FileUnion) == 0;
                }
                filesToo = any && (need & ~listing.FileUnion) == 0;
                if (filesToo && top.Lowest != long.MinValue && usage is null)
                    filesToo = ((long)Scoring.Combine(query.BestSumBelow(above), k, false, depth, 0) << 32) >= top.Lowest;
                if (!filesToo && !listing.HasNewFolders) continue;
            }
            for (int e = 0; e < listing.Count; e++)
            {
                int child = listing.ChildFolder[e];
                if (child < 0 && !filesToo) continue;
                ulong q = above;
                bool own = query.Match(listing.Normalized(e), listing.Sig[e], ref q);
                if (child >= 0 && _slot.TryGetValue(child, out int slot)) mine[slot] = q;
                if (!own || !query.Complete(q)) continue;
                int id = _baseEntries + first + e;
                top.Add(id, Scoring.Combine(query.Sum(q), k, child >= 0, depth, usage is null ? 0 : usage.Of(id)), first + e);
            }
        }
    }

    /// <summary>What decides the place of an entry in the order of a scan: the path of its folder and its name.</summary>
    internal (string[] Folder, string Name) PlaceKey(int id)
    {
        int folder = FolderOf(id);
        return folder < 0 ? ([], "") : (PathOfFolder(folder), EntryText.Decode(OriginalBytes(id)));
    }

    /// <summary>Order of two entries of the same archive in a complete scan. The archive folder comes first.</summary>
    internal static int ComparePlaces((string[] Folder, string Name) a, (string[] Folder, string Name) b)
    {
        if (a.Name.Length == 0 || b.Name.Length == 0) return b.Name.Length == 0 ? (a.Name.Length == 0 ? 0 : 1) : -1;
        int c = ComparePaths(a.Folder, b.Folder);
        return c != 0 ? c : FolderTree.CompareNames(a.Name, b.Name);
    }

    /// <summary>Order in which a complete scan lists the content of two folders: a folder before the folders inside it, siblings by name.</summary>
    static int ComparePaths(string[] a, string[] b)
    {
        int shared = Math.Min(a.Length, b.Length);
        for (int i = 0; i < shared; i++)
        {
            int c = FolderTree.CompareNames(a[i], b[i]);
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    // ---- typo correction ---------------------------------------------------------------------------

    /// <summary>True when the word occurs, in any position, in at least one name.</summary>
    internal bool Occurs(ReadOnlySpan<byte> word, ulong wordSig, CancellationToken ct)
    {
        if (_base.Occurs(word, wordSig, _skips, ct)) return true;
        foreach (var listing in _order)
            for (int e = 0; e < listing.Count; e++)
                if ((wordSig & ~listing.Sig[e]) == 0 && listing.Normalized(e).IndexOf(word) >= 0) return true;
        return false;
    }

    /// <summary>
    /// Gets ready what the first search with a typo needs (the list of known words of the large part),
    /// so that that search does not have to wait for it. Safe to call from any thread, more than once.
    /// </summary>
    public void PrepareCorrection() => _base.Vocabulary();

    /// <summary>The words of the large part with their counts, and the difference the small part makes.</summary>
    internal void AddVocabularies(List<IEnumerable<KeyValuePair<string, int>>> into)
    {
        into.Add(_base.Vocabulary());
        if (_order.Length == 0) return;
        var change = Volatile.Read(ref _vocabularyChange);
        if (change is null)
        {
            change = [];
            int files = _base.FolderCount;
            foreach (var listing in _order)
            {
                for (int e = 0; e < listing.Count; e++) Correction.CountWords(listing.Normalized(e), change);
                if (listing.Folder >= _base.FolderCount) continue;
                for (int f = _base.FirstFile(listing.Folder), end = f + _base.FileCountOf(listing.Folder); f < end; f++)
                    Correction.CountWords(_base.NormalizedBytes(files + f), change, -1);
            }
            for (int g = 0; g < _skips.GoneFrom.Length; g++)
            {
                int from = _skips.GoneFrom[g], to = _skips.GoneTo[g];
                for (int d = from; d < to; d++) Correction.CountWords(_base.NormalizedBytes(d), change, -1);
                for (int f = _base.FirstFile(from); f < _base.FirstFile(to); f++) Correction.CountWords(_base.NormalizedBytes(files + f), change, -1);
            }
            Volatile.Write(ref _vocabularyChange, change);
        }
        into.Add(change);
    }

    // ---- changes -----------------------------------------------------------------------------------

    /// <summary>
    /// A new index where the given folders have the given content. The large part is shared with this
    /// index: the work depends on the size of the folders given and on how much has changed since the
    /// last <see cref="Merged"/>, not on the size of the archive.
    /// </summary>
    /// <exception cref="ArgumentException">A folder is not in the index, or its items are not sorted.</exception>
    public ArchiveIndex Apply(IReadOnlyList<FolderChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0) return this;
        var listings = new Dictionary<int, Listing>(_listings);
        int next = _nextFolder;
        foreach (var change in changes)
        {
            bool known = change.Folder >= 0 && (change.Folder < _base.FolderCount ? !IsGone(change.Folder) : _listings.ContainsKey(change.Folder));
            if (!known) throw new ArgumentException("A changed folder is not in the index.", nameof(changes));
            AddListing(listings, change.Folder, PathOfFolder(change.Folder), change.Items, ref next);
        }

        // A folder of the large part that is gone takes with it what was noted about the folders below it...
        var gone = new List<(int From, int To)>();
        foreach (var listing in listings.Values)
            for (int g = 0; g < listing.GoneFrom.Length; g++) gone.Add((listing.GoneFrom[g], listing.GoneTo[g]));
        gone.Sort();
        var widest = new List<(int From, int To)>();
        foreach (var range in gone)
            if (widest.Count == 0 || range.From >= widest[^1].To) widest.Add(range);
        var alive = new Dictionary<int, Listing>(listings.Count);
        var reach = new Stack<Listing>();
        foreach (var listing in listings.Values)
        {
            if (listing.Folder >= _base.FolderCount || Inside(widest, listing.Folder)) continue;
            alive[listing.Folder] = listing;
            reach.Push(listing);
        }
        // ...and a new folder counts only while the folder that lists it does.
        while (reach.TryPop(out var listing))
        {
            foreach (int child in listing.ChildFolder)
            {
                if (child < 0 || !listings.TryGetValue(child, out var inner) || !alive.TryAdd(child, inner)) continue;
                reach.Push(inner);
            }
        }
        return new ArchiveIndex(_base, alive, next, _order);
    }

    static bool Inside(List<(int From, int To)> ranges, int folder)
    {
        int lo = 0, hi = ranges.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (folder < ranges[mid].From) hi = mid - 1;
            else if (folder >= ranges[mid].To) lo = mid + 1;
            else return true;
        }
        return false;
    }

    bool IsGone(int baseFolder)
    {
        int at = Array.BinarySearch(_skips.GoneFrom, baseFolder);
        if (at >= 0) return true;
        at = ~at - 1;
        return at >= 0 && baseFolder < _skips.GoneTo[at];
    }

    void AddListing(Dictionary<int, Listing> listings, int folder, string[] path, List<ChangeItem>? items, ref int next)
    {
        items ??= [];
        bool inLargePart = folder < _base.FolderCount;
        int count = 0, text = 0;
        var kept = new List<int>();
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (string.IsNullOrEmpty(item.Name)) throw new ArgumentException("An entry has no name.");
            if (i > 0 && FolderTree.CompareNames(items[i - 1].Name, item.Name) >= 0)
                throw new ArgumentException("The entries of a folder must be sorted and without repeated names.");
            if (item.IsDirectory && item.KeptFolder >= 0 && item.KeptFolder < _base.FolderCount)
            {
                if (!inLargePart || _base.ParentOfFolder(item.KeptFolder) != folder) throw new ArgumentException("A folder was kept that is not inside the changed folder.");
                kept.Add(item.KeptFolder);
                continue;
            }
            count++;
            text += item.Name.Length;
        }

        var childFolder = new int[count];
        var sig = new ulong[count];
        var normStart = new int[count + 1];
        var origStart = new int[count + 1];
        var norm = new ByteBuffer(text + 16);
        var orig = new ByteBuffer(text + 16);
        var order = new int[items.Count];
        var scratch = new CharBuffer(64);
        ulong fileUnion = 0;
        bool hasNewFolders = false;
        int e = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.IsDirectory && item.KeptFolder >= 0 && item.KeptFolder < _base.FolderCount)
            {
                order[i] = ~item.KeptFolder;
                continue;
            }
            order[i] = e;
            normStart[e] = norm.Length;
            origStart[e] = orig.Length;
            orig.Advance(EntryText.Encode(item.Name, orig.Reserve(EntryText.MaxEncodedLength(item.Name.Length))));
            scratch.Clear();
            TextNormalizer.Append(item.Name, ref scratch);
            sig[e] = EntryText.Signature(scratch.Written);
            norm.Advance(EntryText.Encode(scratch.Written, norm.Reserve(EntryText.MaxEncodedLength(scratch.Length))));
            if (!item.IsDirectory)
            {
                childFolder[e] = -1;
                fileUnion |= sig[e];
            }
            else if (item.KeptFolder >= 0)
            {
                if (!listings.ContainsKey(item.KeptFolder)) throw new ArgumentException("A folder was kept that is not in the index.");
                childFolder[e] = item.KeptFolder;
                hasNewFolders = true;
            }
            else
            {
                hasNewFolders = true;
                int child = next++;
                childFolder[e] = child;
                AddListing(listings, child, [.. path, item.Name], item.Children, ref next);
            }
            e++;
        }
        normStart[count] = norm.Length;
        origStart[count] = orig.Length;

        // Folders of the large part that were inside and are not kept are gone, with all they contain.
        var goneFrom = new List<int>();
        var goneTo = new List<int>();
        if (inLargePart)
        {
            int k = 0;
            foreach (int child in _base.Subfolders(folder))
            {
                if (k < kept.Count && kept[k] == child) { k++; continue; }
                goneFrom.Add(child);
                goneTo.Add(_base.EndOfFolder(child));
            }
            if (k != kept.Count) throw new ArgumentException("The kept folders are not in order.");
        }
        listings[folder] = new Listing
        {
            Folder = folder,
            Depth = Math.Min(path.Length, byte.MaxValue),
            Path = path,
            ChildFolder = childFolder,
            Sig = sig,
            FileUnion = fileUnion,
            HasNewFolders = hasNewFolders,
            NormStart = normStart,
            OrigStart = origStart,
            Norm = norm.ToArrayAndRelease(),
            Orig = orig.ToArrayAndRelease(),
            Kept = [.. kept],
            Order = order,
            GoneFrom = [.. goneFrom],
            GoneTo = [.. goneTo],
        };
    }

    /// <summary>
    /// What differs between this index and a tree that was read completely, as changes to apply. Null
    /// when the changes would list more than <paramref name="limit"/> entries: then building a new index
    /// from the tree is the better way. An empty list means the content is the same.
    /// </summary>
    public List<FolderChange>? ChangesTo(FolderTree tree, int limit)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var changes = new List<FolderChange>();
        var pending = new Stack<(int Node, int Folder)>();
        var children = new List<(int Id, int Folder)>();
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        pending.Push((FolderTree.Root, RootFolder));
        long listed = 0;
        while (pending.TryPop(out var pair))
        {
            var nodes = tree.ChildrenOf(pair.Node);
            ChildrenInOrder(pair.Folder, children);
            bool same = nodes.Length == children.Count;
            for (int i = 0; same && i < nodes.Length; i++)
                same = tree.IsDirectory(nodes[i]) == (children[i].Folder >= 0) && EntryText.Equals(OriginalBytes(children[i].Id), tree.NameOf(nodes[i]));
            if (same)
            {
                for (int i = 0; i < nodes.Length; i++)
                    if (children[i].Folder >= 0 && (tree.ChildCount(nodes[i]) > 0 || HasChildren(children[i].Folder)))
                        pending.Push((nodes[i], children[i].Folder));
                continue;
            }
            byName.Clear();
            foreach (var (id, folder) in children)
                if (folder >= 0) byName[EntryText.Decode(OriginalBytes(id))] = folder;
            var items = new List<ChangeItem>(nodes.Length);
            foreach (int node in nodes)
            {
                string name = tree.NameOf(node);
                if (!tree.IsDirectory(node)) items.Add(new ChangeItem(name, false));
                else if (byName.TryGetValue(name, out int folder))
                {
                    items.Add(new ChangeItem(name, true) { KeptFolder = folder });
                    if (tree.ChildCount(node) > 0 || HasChildren(folder)) pending.Push((node, folder));
                }
                else items.Add(new ChangeItem(name, true) { Children = tree.ItemsBelow(node, ref listed) });
            }
            listed += nodes.Length;
            if (listed > limit) return null;
            changes.Add(new FolderChange(pair.Folder, items));
        }
        return changes;
    }

    // ---- saving the small part ---------------------------------------------------------------------

    /// <summary>The content of the small part, to be written to disk.</summary>
    public List<SavedListing> PendingListings()
    {
        var result = new List<SavedListing>(_order.Length);
        foreach (var listing in _order)
        {
            var items = new List<SavedItem>(listing.Order.Length);
            foreach (int o in listing.Order)
            {
                if (o >= 0) items.Add(new SavedItem(EntryText.Decode(listing.Original(o)), listing.ChildFolder[o] >= 0, false));
                else items.Add(new SavedItem(_base.NameOf(~o), true, true));
            }
            result.Add(new SavedListing(listing.Path, listing.Folder >= _base.FolderCount, items));
        }
        return result;
    }

    /// <summary>
    /// This index, which must have nothing in its small part, with the saved changes applied. Null when
    /// they do not fit it: they were written for another content.
    /// </summary>
    public ArchiveIndex? WithSavedChanges(IReadOnlyList<SavedListing> saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        if (_order.Length != 0) throw new InvalidOperationException("Saved changes go on an index without changes.");
        if (saved.Count == 0) return this;
        try
        {
            var newFolders = new Dictionary<string, SavedListing>(StringComparer.Ordinal);
            foreach (var listing in saved)
                if (listing.IsNew) newFolders[string.Join('\0', listing.Path)] = listing;
            var changes = new List<FolderChange>();
            foreach (var listing in saved)
            {
                if (listing.IsNew) continue;
                int folder = FindFolder(listing.Path);
                if (folder < 0) return null;
                changes.Add(new FolderChange(folder, Items(listing, folder)));
            }
            return Apply(changes);

            List<ChangeItem> Items(SavedListing listing, int folder)
            {
                var items = new List<ChangeItem>(listing.Items.Count);
                foreach (var item in listing.Items)
                {
                    if (!item.IsDirectory)
                    {
                        items.Add(new ChangeItem(item.Name, false));
                    }
                    else if (item.Kept)
                    {
                        int kept = folder < 0 ? -1 : FindChildFolder(folder, item.Name);
                        if (kept < 0 || !EntryText.Equals(_base.OriginalBytes(kept), item.Name)) throw new ArgumentException("A kept folder is not in the index.");
                        items.Add(new ChangeItem(item.Name, true) { KeptFolder = kept });
                    }
                    else
                    {
                        newFolders.TryGetValue(string.Join('\0', [.. listing.Path, item.Name]), out var inner);
                        items.Add(new ChangeItem(item.Name, true) { Children = inner is null ? null : Items(inner, -1) });
                    }
                }
                return items;
            }
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
