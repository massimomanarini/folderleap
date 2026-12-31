namespace FolderLeap.Core;

/// <summary>
/// Collects entries and checks the invariants the search relies on: a parent is added before its
/// children, only folders have children, roots are folders, names are not empty.
/// </summary>
public sealed class NameIndexBuilder
{
    BaseBuilder _builder;
    bool[] _isDir;
    int _count;
    bool _built;

    public NameIndexBuilder(int capacity = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _builder = new BaseBuilder(capacity);
        _isDir = new bool[Math.Max(capacity, 4)];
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

        if (_count == _isDir.Length) Array.Resize(ref _isDir, Math.Max(_count * 2, 256));
        _isDir[_count] = isDirectory;
        _builder.Add(name, parent, isDirectory);
        return _count++;
    }

    /// <summary>Creates the index. The builder cannot be used afterwards.</summary>
    public NameIndex Build()
    {
        if (_built) throw new InvalidOperationException("Build has already been called.");
        _built = true;
        var index = new NameIndex(_builder.Build());
        _isDir = [];
        return index;
    }
}
