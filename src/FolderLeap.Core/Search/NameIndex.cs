using System.Buffers;

namespace FolderLeap.Core;

/// <summary>One search result: the entry and its score. Higher scores come first.</summary>
public readonly record struct Hit(int Id, int Score);

/// <summary>Results of a search, and the query actually used when typos were corrected.</summary>
public sealed record SearchResult(IReadOnlyList<Hit> Hits, string? CorrectedQuery);

/// <summary>
/// Immutable, thread-safe index of folder and file names. Entries form a forest: every configured
/// root is an entry with parent -1, and a parent always comes before its children. Searching relies
/// on that order, and <see cref="NameIndexBuilder"/> enforces it.
/// </summary>
public sealed partial class NameIndex
{
    /// <summary>Distinct query words taken into account. Any further word is ignored.</summary>
    public const int MaxQueryWords = 16;

    const int BitsPerWord = 4;          // one MatchKind per query word, packed in a ulong
    const ulong WordMask = 0xF;
    const ulong LowBits = 0x1111_1111_1111_1111;
    const int CancellationStride = 0x3FFF;

    readonly string[] _names;           // original names, for display
    readonly int[] _parent;             // -1 = configured root
    readonly bool[] _isDir;
    readonly byte[] _depth;             // 0 = root, saturates at 255
    readonly char[] _text;              // all normalized names, back to back
    readonly int[] _start;              // normalized name i is _text[_start[i].._start[i + 1]]
    readonly ulong[] _sig;              // which characters occur in normalized name i
    readonly Dictionary<string, int> _vocabulary;

    public static NameIndex Empty { get; } = new NameIndexBuilder().Build();

    internal NameIndex(string[] names, int[] parent, bool[] isDir, byte[] depth, int count)
    {
        TextNormalizer.EnsureSupported();
        _names = names;
        _parent = parent;
        _isDir = isDir;
        _depth = depth;
        Count = count;

        long estimate = 0;
        for (int i = 0; i < count; i++) estimate += names[i].Length;
        var buffer = new CharBuffer((int)Math.Min(estimate, Array.MaxLength));
        _start = new int[count + 1];
        _sig = new ulong[count];
        for (int i = 0; i < count; i++)
        {
            int from = buffer.Length;
            _start[i] = from;
            TextNormalizer.Append(names[i], ref buffer);
            _sig[i] = Signature(buffer.Written[from..]);
        }
        _start[count] = buffer.Length;
        _text = buffer.ToArrayAndRelease();
        _vocabulary = BuildVocabulary();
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

    public int Count { get; }

    public string GetName(int id) => _names[Check(id)];

    /// <summary>Parent entry, or -1 for a configured root.</summary>
    public int GetParent(int id) => _parent[Check(id)];

    public bool IsDirectory(int id) => _isDir[Check(id)];

    /// <summary>Levels below the configured root (0 for the root itself). Saturates at 255.</summary>
    public int GetDepth(int id) => _depth[Check(id)];

    /// <summary>The configured root that contains the entry.</summary>
    public int GetRoot(int id)
    {
        Check(id);
        while (_parent[id] >= 0) id = _parent[id];
        return id;
    }

    /// <summary>Names from the root down to the entry, joined by <paramref name="separator"/>.</summary>
    public string PathOf(int id, char separator = '\\')
    {
        Check(id);
        var parts = new Stack<string>();
        for (; id >= 0; id = _parent[id]) parts.Push(_names[id]);
        return string.Join(separator, parts);
    }

    /// <summary>Names below the root down to the entry; empty for the root itself.</summary>
    public string RelativePathOf(int id, char separator = '\\')
    {
        Check(id);
        var parts = new Stack<string>();
        for (; _parent[id] >= 0; id = _parent[id]) parts.Push(_names[id]);
        return string.Join(separator, parts);
    }

    int Check(int id)
    {
        if ((uint)id >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(id));
        return id;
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
        int k = words.Length;
        int limit = Math.Min(max, Count);
        if (k == 0 || limit == 0) return [];

        var wordSigs = new ulong[k];
        Span<int> points = stackalloc int[5];
        for (int t = 0; t < k; t++) wordSigs[t] = Signature(words[t]);
        for (int r = 0; r < points.Length; r++) points[r] = Scoring.Points((MatchKind)r);
        ulong allWords = k == MaxQueryWords ? LowBits : LowBits & ((1UL << (k * BitsPerWord)) - 1);

        int count = Count;
        int[] parent = _parent, start = _start;
        ulong[] sigs = _sig;
        char[] text = _text;

        // acc[i]: for every query word, the best MatchKind found in entry i or above it.
        var acc = ArrayPool<ulong>.Shared.Rent(count);
        var top = new PriorityQueue<Hit, long>(Math.Min(limit, 1024));
        long lowestKept = long.MinValue;
        try
        {
            for (int i = 0; i < count; i++)
            {
                if ((i & CancellationStride) == 0) ct.ThrowIfCancellationRequested();
                int p = parent[i];
                ulong q = p < 0 ? 0 : acc[p];
                ulong sig = sigs[i];
                bool own = false;
                for (int t = 0; t < k; t++)
                {
                    if ((wordSigs[t] & ~sig) != 0) continue;    // a character is missing: cannot match
                    int from = start[i];
                    ulong kind = (ulong)Classify(text.AsSpan(from, start[i + 1] - from), words[t]);
                    if (kind == 0) continue;
                    own = true;
                    int shift = t * BitsPerWord;
                    if (kind > ((q >> shift) & WordMask)) q = (q & ~(WordMask << shift)) | (kind << shift);
                }
                acc[i] = q;
                if (!own) continue;                             // nothing of the query in this name
                ulong present = (q | (q >> 1) | (q >> 2) | (q >> 3)) & allWords;
                if (present != allWords) continue;              // some word is missing along the path

                int sum = 0;
                for (int t = 0; t < k; t++) sum += points[(int)((q >> (t * BitsPerWord)) & WordMask)];
                int score = Scoring.Combine(sum, k, _isDir[i], _depth[i], usage.IsEmpty ? 0 : usage[i]);

                long key = ((long)score << 32) - i;             // higher score first, then lower id
                if (top.Count < limit)
                {
                    top.Enqueue(new Hit(i, score), key);
                    if (top.Count == limit) top.TryPeek(out _, out lowestKept);
                }
                else if (key > lowestKept)
                {
                    top.DequeueEnqueue(new Hit(i, score), key);
                    top.TryPeek(out _, out lowestKept);
                }
            }
        }
        finally
        {
            ArrayPool<ulong>.Shared.Return(acc);
        }

        var hits = new List<Hit>(top.Count);
        while (top.TryDequeue(out var hit, out _)) hits.Add(hit);
        hits.Reverse();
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

    /// <summary>Best way <paramref name="word"/> occurs in the normalized <paramref name="name"/>.</summary>
    static MatchKind Classify(ReadOnlySpan<char> name, ReadOnlySpan<char> word)
    {
        var best = MatchKind.None;
        int from = 0;
        while (true)
        {
            int p = name[from..].IndexOf(word);
            if (p < 0) return best;
            p += from;
            bool begins = p == 0 || name[p - 1] == ' ';
            bool ends = p + word.Length == name.Length || name[p + word.Length] == ' ';
            if (begins && ends) return word.Length == name.Length ? MatchKind.WholeName : MatchKind.WholeWord;
            if (begins) best = MatchKind.WordPrefix;
            else if (best == MatchKind.None) best = MatchKind.Inside;
            from = p + 1;
        }
    }

    /// <summary>
    /// 64-bit set of the characters of a normalized text. If a word occurs in a name, the word's
    /// signature is a subset of the name's: a cheap test that rejects most names without comparing text.
    /// Letters and digits get their own bits; everything else shares the remaining ones.
    /// </summary>
    static ulong Signature(ReadOnlySpan<char> normalized)
    {
        ulong set = 0;
        foreach (char c in normalized)
        {
            if (c == ' ') continue;
            int bit = (uint)(c - 'a') < 26 ? c - 'a'
                : (uint)(c - '0') < 10 ? 26 + (c - '0')
                : 36 + c % 28;
            set |= 1UL << bit;
        }
        return set;
    }

    ReadOnlySpan<char> NormalizedName(int id) => _text.AsSpan(_start[id], _start[id + 1] - _start[id]);
}
