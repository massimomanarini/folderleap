namespace FolderLeap.Core;

/// <summary>
/// Collects entries and checks the invariants the search relies on: a parent is added before its
/// children, only folders have children, roots are folders, names are not empty.
/// </summary>
public sealed class NameIndexBuilder
{
    string[] _names;
    int[] _parent;
    bool[] _isDir;
    byte[] _depth;
    int _count;
    bool _built;

    public NameIndexBuilder(int capacity = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _names = new string[capacity];
        _parent = new int[capacity];
        _isDir = new bool[capacity];
        _depth = new byte[capacity];
    }

    public int Count => _count;

    /// <summary>Adds an entry and returns its id.</summary>
    /// <param name="name">Name as shown to the user. For a root, its label.</param>
    /// <param name="parent">Id returned by an earlier call, or -1 for a configured root.</param>
    /// <param name="isDirectory">True for a folder.</param>
    public int Add(string name, int parent, bool isDirectory)
    {
        if (_built) throw new InvalidOperationException("Build has already been called.");
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0) throw new ArgumentException("A name cannot be empty.", nameof(name));
        if (parent < -1 || parent >= _count)
            throw new ArgumentOutOfRangeException(nameof(parent), parent,
                "A parent must be -1 or an entry added earlier: parents come before their children.");
        if (parent >= 0 && !_isDir[parent])
            throw new ArgumentException("Only a folder can have children.", nameof(parent));
        if (parent < 0 && !isDirectory)
            throw new ArgumentException("A root must be a folder.", nameof(isDirectory));

        if (_count == _names.Length) Grow();
        int id = _count++;
        _names[id] = name;
        _parent[id] = parent;
        _isDir[id] = isDirectory;
        _depth[id] = parent < 0 ? (byte)0 : (byte)Math.Min(_depth[parent] + 1, byte.MaxValue);
        return id;
    }

    /// <summary>Creates the index. The builder cannot be used afterwards.</summary>
    public NameIndex Build()
    {
        if (_built) throw new InvalidOperationException("Build has already been called.");
        _built = true;
        if (_names.Length != _count)
        {
            Array.Resize(ref _names, _count);
            Array.Resize(ref _parent, _count);
            Array.Resize(ref _isDir, _count);
            Array.Resize(ref _depth, _count);
        }
        var index = new NameIndex(_names, _parent, _isDir, _depth, _count);
        _names = [];
        _parent = [];
        _isDir = [];
        _depth = [];
        return index;
    }

    void Grow()
    {
        long wanted = Math.Max((long)_names.Length * 2, 256);
        if (wanted > Array.MaxLength) wanted = Array.MaxLength;
        if (wanted <= _names.Length) throw new InvalidOperationException("Too many entries.");
        int size = (int)wanted;
        Array.Resize(ref _names, size);
        Array.Resize(ref _parent, size);
        Array.Resize(ref _isDir, size);
        Array.Resize(ref _depth, size);
    }
}
