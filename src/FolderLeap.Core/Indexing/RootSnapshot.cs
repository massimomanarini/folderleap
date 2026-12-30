namespace FolderLeap.Core;

/// <summary>
/// Everything found under one configured root at one moment: names, parents and folder flags.
/// The root itself is not an entry; parent -1 means "directly inside the root".
/// Immutable. As in the index, a parent always comes before its children.
/// </summary>
public sealed class RootSnapshot
{
    readonly string[] _names;
    readonly int[] _parents;
    readonly bool[] _isDir;
    int[]? _firstChild;     // index 0 is the root, index i + 1 is entry i
    int[]? _nextSibling;

    /// <summary>Takes ownership of the arrays. Throws if they break an invariant.</summary>
    public RootSnapshot(string rootPath, DateTime scannedAtUtc, string[] names, int[] parents, bool[] isDirectory)
    {
        ArgumentNullException.ThrowIfNull(rootPath);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(parents);
        ArgumentNullException.ThrowIfNull(isDirectory);
        if (names.Length != parents.Length || names.Length != isDirectory.Length)
            throw new ArgumentException("The three arrays must have the same length.");
        for (int i = 0; i < names.Length; i++)
        {
            if (string.IsNullOrEmpty(names[i])) throw new ArgumentException($"Entry {i} has no name.");
            int parent = parents[i];
            if (parent < -1 || parent >= i) throw new ArgumentException($"Entry {i} comes before its parent.");
            if (parent >= 0 && !isDirectory[parent]) throw new ArgumentException($"The parent of entry {i} is not a folder.");
        }
        RootPath = rootPath;
        ScannedAtUtc = scannedAtUtc;
        _names = names;
        _parents = parents;
        _isDir = isDirectory;
    }

    public string RootPath { get; }

    public DateTime ScannedAtUtc { get; }

    /// <summary>Number of entries, the root excluded.</summary>
    public int Count => _names.Length;

    public string GetName(int id) => _names[id];

    public int GetParent(int id) => _parents[id];

    public bool IsDirectory(int id) => _isDir[id];

    /// <summary>True when both snapshots list exactly the same entries in the same order.</summary>
    public bool ContentEquals(RootSnapshot other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Count != other.Count) return false;
        if (!_parents.AsSpan().SequenceEqual(other._parents)) return false;
        if (!_isDir.AsSpan().SequenceEqual(other._isDir)) return false;
        for (int i = 0; i < _names.Length; i++)
            if (!string.Equals(_names[i], other._names[i], StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>
    /// Entry reached from the root by following <paramref name="names"/>, or -2 when it does not exist.
    /// An empty list is the root (-1).
    /// </summary>
    public int Find(IReadOnlyList<string> names)
    {
        int current = -1;
        foreach (var name in names)
        {
            int found = -2;
            for (int child = FirstChild(current); child >= 0; child = _nextSibling![child + 1])
            {
                if (!string.Equals(_names[child], name, StringComparison.Ordinal)) continue;
                found = child;
                break;
            }
            if (found < 0) return -2;
            current = found;
        }
        return current;
    }

    /// <summary>Entries directly inside <paramref name="parent"/> (-1 = the root), in index order.</summary>
    public IEnumerable<int> Children(int parent)
    {
        for (int child = FirstChild(parent); child >= 0; child = _nextSibling![child + 1]) yield return child;
    }

    int FirstChild(int parent)
    {
        if (_firstChild is null) BuildChildLists();
        return _firstChild![parent + 1];
    }

    void BuildChildLists()
    {
        lock (_names)
        {
            if (_firstChild is not null) return;
            var first = new int[Count + 1];
            var next = new int[Count + 1];
            Array.Fill(first, -1);
            Array.Fill(next, -1);
            for (int i = Count - 1; i >= 0; i--)
            {
                int slot = _parents[i] + 1;
                next[i + 1] = first[slot];
                first[slot] = i;
            }
            _nextSibling = next;
            Volatile.Write(ref _firstChild, first);
        }
    }
}
