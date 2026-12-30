namespace FolderLeap.Core.Tests;

/// <summary>
/// Builds an index from readable paths. "A/B/" is a folder, "A/B/file.pdf" a file;
/// folders along the way are created on first use, in order of appearance.
/// </summary>
public sealed class TestTree
{
    readonly List<string> _names = [];
    readonly List<int> _parents = [];
    readonly List<bool> _isDir = [];
    readonly Dictionary<string, int> _ids = [];

    public TestTree(params string[] paths)
    {
        foreach (var path in paths) Add(path);
        Index = NameIndex.Create(_names, _parents, _isDir);
    }

    public NameIndex Index { get; }

    /// <summary>Id of an entry given its path with '/' separators and no trailing slash.</summary>
    public int Id(string path) => _ids[path];

    public int[] Usage(params (string Path, int Uses)[] items)
    {
        var usage = new int[Index.Count];
        foreach (var (path, uses) in items) usage[Id(path)] = uses;
        return usage;
    }

    public string Top(string query, int max = 10)
    {
        var hits = Index.SearchWithCorrection(query, max).Hits;
        return hits.Count == 0 ? "" : Index.PathOf(hits[0].Id, '/');
    }

    public List<string> Paths(string query, int max = 50, int[]? usage = null) =>
        Index.Search(query, max, usage).Select(h => Index.PathOf(h.Id, '/')).ToList();

    public int Score(string query, string path)
    {
        int id = Id(path);
        foreach (var hit in Index.Search(query, Index.Count))
            if (hit.Id == id) return hit.Score;
        throw new CheckException($"[{query}] does not return {path}");
    }

    void Add(string path)
    {
        bool folder = path.EndsWith('/');
        var parts = path.TrimEnd('/').Split('/');
        int parent = -1;
        string key = "";
        for (int i = 0; i < parts.Length; i++)
        {
            key = i == 0 ? parts[0] : key + "/" + parts[i];
            bool isDir = folder || i < parts.Length - 1;
            if (!_ids.TryGetValue(key, out int id))
            {
                id = _names.Count;
                _names.Add(parts[i]);
                _parents.Add(parent);
                _isDir.Add(isDir);
                _ids.Add(key, id);
            }
            parent = id;
        }
    }
}
