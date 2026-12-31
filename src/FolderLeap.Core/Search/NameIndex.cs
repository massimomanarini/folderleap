namespace FolderLeap.Core;

/// <summary>One search result: the entry and its score. Higher scores come first.</summary>
public readonly record struct Hit(int Id, int Score);

/// <summary>Results of a search, and the query actually used when typos were corrected.</summary>
public sealed record SearchResult(IReadOnlyList<Hit> Hits, string? CorrectedQuery);

/// <summary>
/// Immutable, thread-safe index of folder and file names given as plain lists. Entries form a forest:
/// a root is an entry with parent -1, and a parent always comes before its children
/// (<see cref="NameIndexBuilder"/> enforces it). An entry is known by its place in the lists.
///
/// The program itself keeps one <see cref="ArchiveIndex"/> per archive, which can also change a little
/// at a time; this class is the same search engine over lists that never change, and is what the tests
/// of the search rules and the benchmark use.
/// </summary>
public sealed class NameIndex
{
    /// <summary>Distinct query words taken into account. Any further word is ignored.</summary>
    public const int MaxQueryWords = 16;

    readonly BaseIndex _base;

    public static NameIndex Empty { get; } = new NameIndexBuilder().Build();

    internal NameIndex(BaseIndex index)
    {
        TextNormalizer.EnsureSupported();
        _base = index;
    }

    /// <summary>Builds an index from parallel lists. Throws if the data breaks an invariant.</summary>
    public static NameIndex Create(IReadOnlyList<string> names, IReadOnlyList<int> parents, IReadOnlyList<bool> isDirectory)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(parents);
        ArgumentNullException.ThrowIfNull(isDirectory);
        if (names.Count != parents.Count || names.Count != isDirectory.Count)
            throw new ArgumentException("The three lists must have the same length.");
        var builder = new NameIndexBuilder(names.Count);
        for (int i = 0; i < names.Count; i++) builder.Add(names[i], parents[i], isDirectory[i]);
        return builder.Build();
    }

    public int Count => _base.Count;

    public string GetName(int id) => _base.NameOf(Entry(id));

    /// <summary>Parent entry, or -1 for a configured root.</summary>
    public int GetParent(int id)
    {
        int parent = _base.ParentOf(Entry(id));
        return parent < 0 ? -1 : _base.PositionOf(parent);
    }

    public bool IsDirectory(int id) => _base.IsFolder(Entry(id));

    /// <summary>Levels below the configured root (0 for the root itself). Saturates at 255.</summary>
    public int GetDepth(int id) => _base.DepthOf(Entry(id));

    /// <summary>The configured root that contains the entry.</summary>
    public int GetRoot(int id)
    {
        int entry = Entry(id);
        for (int parent = _base.ParentOf(entry); parent >= 0; parent = _base.ParentOf(entry)) entry = parent;
        return _base.PositionOf(entry);
    }

    /// <summary>Names from the root down to the entry, joined by <paramref name="separator"/>.</summary>
    public string PathOf(int id, char separator = '\\')
    {
        var parts = new Stack<string>();
        for (int entry = Entry(id); entry >= 0; entry = _base.ParentOf(entry)) parts.Push(_base.NameOf(entry));
        return string.Join(separator, parts);
    }

    /// <summary>Names below the root down to the entry; empty for the root itself.</summary>
    public string RelativePathOf(int id, char separator = '\\')
    {
        var parts = new Stack<string>();
        for (int entry = Entry(id); _base.ParentOf(entry) >= 0; entry = _base.ParentOf(entry)) parts.Push(_base.NameOf(entry));
        return string.Join(separator, parts);
    }

    int Entry(int id)
    {
        if ((uint)id >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(id));
        return _base.EntryAt(id);
    }

    /// <summary>
    /// Splits a query into the words that are searched: normalized, without duplicates,
    /// at most <see cref="MaxQueryWords"/>.
    /// </summary>
    public static string[] ParseQuery(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var words = TextNormalizer.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int n = 0;
        for (int i = 0; i < words.Length && n < MaxQueryWords; i++)
        {
            if (Array.IndexOf(words, words[i], 0, n) < 0) words[n++] = words[i];
        }
        return n == words.Length ? words : words[..n];
    }

    /// <summary>
    /// Finds the best entries. An entry is returned when every query word occurs in its name or in the
    /// name of one of its ancestors, and at least one occurs in its own name. Order: score descending,
    /// then entry id ascending, so equal scores keep the order of the index.
    /// </summary>
    /// <param name="query">One or more words, in any order.</param>
    /// <param name="max">Maximum number of results.</param>
    /// <param name="usage">Empty, or the number of recent uses of each entry (one value per entry).</param>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public List<Hit> Search(string query, int max, ReadOnlySpan<int> usage = default, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegative(max);
        if (!usage.IsEmpty && usage.Length != Count)
            throw new ArgumentException("Usage must be empty or have one value per entry.", nameof(usage));
        ct.ThrowIfCancellationRequested();

        var words = ParseQuery(query);
        int limit = Math.Min(max, Count);
        if (words.Length == 0 || limit == 0) return [];

        UsageBoost? boost = null;
        for (int id = 0; id < usage.Length; id++)
        {
            if (usage[id] == 0) continue;
            int entry = _base.EntryAt(id);
            (boost ??= new UsageBoost()).Add(entry, usage[id], _base.IsFolder(entry) ? -1 : _base.ParentOf(entry));
        }

        var top = new TopHits(limit);
        var found = BaseIndex.RentFound(_base.FolderCount);
        try
        {
            _base.Search(new SearchQuery(words), top, found, BaseIndex.Skips.None, boost, ct);
        }
        finally
        {
            BaseIndex.ReturnFound(found);
        }
        var candidates = top.TakeSorted();
        var hits = new List<Hit>(candidates.Count);
        foreach (var candidate in candidates) hits.Add(new Hit(candidate.Position, candidate.Score));
        return hits;
    }

    /// <summary>
    /// Searches, and only when nothing is found tries once more with typos corrected.
    /// </summary>
    public SearchResult SearchWithCorrection(string query, int max, ReadOnlySpan<int> usage = default, CancellationToken ct = default)
    {
        var hits = Search(query, max, usage, ct);
        if (hits.Count > 0 || max == 0) return new SearchResult(hits, null);
        string? corrected = Correct(query, ct);
        if (corrected is null) return new SearchResult(hits, null);
        hits = Search(corrected, max, usage, ct);
        return new SearchResult(hits, hits.Count > 0 ? corrected : null);
    }

    /// <summary>
    /// Replaces each query word that occurs nowhere in the index with the closest known word
    /// (Damerau-Levenshtein distance 1, or 2 for long words). Returns the corrected query,
    /// or null when there is nothing to correct. Only words of letters, between
    /// <see cref="Scoring.CorrectionMinLength"/> and <see cref="Scoring.CorrectionMaxLength"/> characters,
    /// are corrected or proposed: codes and numbers are left out on purpose.
    /// </summary>
    public string? Correct(string query, CancellationToken ct = default) =>
        Correction.Correct(query,
            (parsed, t) => _base.Occurs(parsed.Words[t], parsed.Sigs[t], BaseIndex.Skips.None, ct),
            [_base.Vocabulary()], ct);
}
