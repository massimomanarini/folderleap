using System.Buffers;

namespace FolderLeap.Core;

/// <summary>
/// The large, immutable part of an index: names in compact form, laid out for searching.
///
/// Folders and files are kept apart. Folders are numbered so that a folder is followed at once by
/// everything below it ("preorder"): a parent always comes before its children, and a whole branch is
/// one range of numbers. The files of a folder are next to each other. For each folder the index knows
/// which characters occur in the names of its files, so a folder whose files cannot match is left out
/// with one test; and when the list of results is full, a folder whose files could not score enough to
/// enter it is left out as well.
///
/// Every entry has a position: with equal scores the entry with the lower position comes first. The
/// position is the order in which the entries were added to the builder.
/// </summary>
internal sealed class BaseIndex
{
    const int CancellationStride = 0x3FF;

    // Folders, in preorder.
    readonly int[] _dParent;        // folder number, or -1
    readonly int[] _dEnd;           // first folder after this one and all the folders below it
    readonly byte[] _dDepth;        // 0 = root, saturates at 255
    readonly ulong[] _dSig;         // characters of the folder's own name
    readonly ulong[] _dUnion;       // characters of the names of the files directly inside
    readonly int[] _dPos;
    readonly int[] _fFirst;         // files of folder d: _fFirst[d] .. _fFirst[d + 1] - 1
    // Files, grouped by folder.
    readonly ulong[] _fSig;
    readonly int[] _fPos;
    // Text, by position.
    readonly int[] _normStart;      // normalized name at position p: _norm[_normStart[p] .. _normStart[p + 1]]
    readonly int[] _origStart;
    readonly byte[] _norm;
    readonly byte[] _orig;

    int[]? _byPosition;             // position -> entry id, built when first asked for
    Dictionary<string, int>? _vocabulary;
    readonly Lock _lazy = new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<int, int[]> _subfolderLists = new();

    internal BaseIndex(int[] dParent, int[] dEnd, byte[] dDepth, ulong[] dSig, ulong[] dUnion, int[] dPos, int[] fFirst,
        ulong[] fSig, int[] fPos, int[] normStart, int[] origStart, byte[] norm, byte[] orig)
    {
        _dParent = dParent;
        _dEnd = dEnd;
        _dDepth = dDepth;
        _dSig = dSig;
        _dUnion = dUnion;
        _dPos = dPos;
        _fFirst = fFirst;
        _fSig = fSig;
        _fPos = fPos;
        _normStart = normStart;
        _origStart = origStart;
        _norm = norm;
        _orig = orig;
    }

    public int FolderCount => _dParent.Length;

    public int FileCount => _fSig.Length;

    /// <summary>Entries: folders have ids 0 .. FolderCount - 1, files follow.</summary>
    public int Count => _dParent.Length + _fSig.Length;

    public long TextBytes => (long)_normStart[^1] + _origStart[^1];

    public int OriginalTextBytes => _origStart[^1];

    public int NormalizedTextBytes => _normStart[^1];

    public bool IsFolder(int id) => id < _dParent.Length;

    public int PositionOf(int id) => id < _dParent.Length ? _dPos[id] : _fPos[id - _dParent.Length];

    public int ParentOfFolder(int folder) => _dParent[folder];

    public int EndOfFolder(int folder) => _dEnd[folder];

    public int DepthOfFolder(int folder) => _dDepth[folder];

    public int FirstFile(int folder) => _fFirst[folder];

    public int FileCountOf(int folder) => _fFirst[folder + 1] - _fFirst[folder];

    /// <summary>The folder a file is in.</summary>
    public int FolderOfFile(int file)
    {
        int lo = 0, hi = _dParent.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >>> 1;
            if (_fFirst[mid] <= file) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>The folder that contains an entry, or -1.</summary>
    public int ParentOf(int id) => id < _dParent.Length ? _dParent[id] : FolderOfFile(id - _dParent.Length);

    public int DepthOf(int id) => id < _dParent.Length ? _dDepth[id] : Math.Min(_dDepth[FolderOfFile(id - _dParent.Length)] + 1, byte.MaxValue);

    public ReadOnlySpan<byte> OriginalBytes(int id)
    {
        int p = PositionOf(id);
        return _orig.AsSpan(_origStart[p], _origStart[p + 1] - _origStart[p]);
    }

    public ReadOnlySpan<byte> NormalizedBytes(int id)
    {
        int p = PositionOf(id);
        return _norm.AsSpan(_normStart[p], _normStart[p + 1] - _normStart[p]);
    }

    public ulong SignatureOf(int id) => id < _dParent.Length ? _dSig[id] : _fSig[id - _dParent.Length];

    public string NameOf(int id) => EntryText.Decode(OriginalBytes(id));

    /// <summary>The entry at a position. Builds a table the first time it is called.</summary>
    public int EntryAt(int position)
    {
        var table = _byPosition;
        if (table is null)
        {
            lock (_lazy)
            {
                table = _byPosition;
                if (table is null)
                {
                    table = new int[Count];
                    for (int d = 0; d < _dPos.Length; d++) table[_dPos[d]] = d;
                    for (int f = 0; f < _fPos.Length; f++) table[_fPos[f]] = _dPos.Length + f;
                    _byPosition = table;
                }
            }
        }
        return table[position];
    }

    /// <summary>
    /// The folders directly inside a folder, in order. For a folder with many of them the list is kept,
    /// so that finding one by name does not mean walking them all each time.
    /// </summary>
    public int[] Subfolders(int folder)
    {
        if (_subfolderLists.TryGetValue(folder, out var known)) return known;
        int count = 0;
        for (int c = folder + 1; c < _dEnd[folder]; c = _dEnd[c]) count++;
        var list = count == 0 ? [] : new int[count];
        count = 0;
        for (int c = folder + 1; c < _dEnd[folder]; c = _dEnd[c]) list[count++] = c;
        if (list.Length >= 64) _subfolderLists.TryAdd(folder, list);
        return list;
    }

    /// <summary>
    /// What a search skips in this part of the index because the small part replaces it: whole branches
    /// that are gone, and folders whose files are listed there instead. All sorted, without overlaps.
    /// </summary>
    internal sealed class Skips(int[] goneFrom, int[] goneTo, int[] replacedFolders)
    {
        public static readonly Skips None = new([], [], []);
        public readonly int[] GoneFrom = goneFrom, GoneTo = goneTo, ReplacedFolders = replacedFolders;
    }

    /// <summary>
    /// Adds to <paramref name="top"/> the entries that answer the query. <paramref name="found"/> must have
    /// room for one value per folder; afterwards it holds, for every folder that was not skipped, what was
    /// found in its name and above it.
    /// </summary>
    public void Search(SearchQuery query, TopHits top, ulong[] found, Skips skips, UsageBoost? usage, CancellationToken ct)
    {
        int folders = _dParent.Length;
        int[] parent = _dParent, dPos = _dPos, normStart = _normStart, fFirst = _fFirst, fPos = _fPos;
        ulong[] dSig = _dSig, fSig = _fSig;
        byte[] norm = _norm, depth = _dDepth;
        int k = query.Count;
        int[] goneFrom = skips.GoneFrom, goneTo = skips.GoneTo, replaced = skips.ReplacedFolders;

        ulong[] sigs = query.Sigs;
        int gone = 0, nextGone = goneFrom.Length > 0 ? goneFrom[0] : int.MaxValue;
        for (int d = 0; d < folders; d++)
        {
            if (d == nextGone)
            {
                d = goneTo[gone++] - 1;
                nextGone = gone < goneFrom.Length ? goneFrom[gone] : int.MaxValue;
                continue;
            }
            if ((d & CancellationStride) == 0) ct.ThrowIfCancellationRequested();
            int p = parent[d];
            ulong q = p < 0 ? 0 : found[p];
            ulong sig = dSig[d];
            bool maybe = (sigs[0] & ~sig) == 0;
            for (int t = 1; !maybe && t < sigs.Length; t++) maybe = (sigs[t] & ~sig) == 0;
            if (!maybe)
            {
                found[d] = q;       // most names: a character of every word is missing
                continue;
            }
            int pos = dPos[d];
            int from = normStart[pos];
            bool own = query.Match(norm.AsSpan(from, normStart[pos + 1] - from), sig, ref q);
            found[d] = q;
            if (!own || !query.Complete(q)) continue;
            top.Add(d, Scoring.Combine(query.Sum(q), k, true, depth[d], usage is null ? 0 : usage.Of(d)), pos);
        }

        gone = 0;
        nextGone = goneFrom.Length > 0 ? goneFrom[0] : int.MaxValue;
        int hidden = 0, nextHidden = replaced.Length > 0 ? replaced[0] : int.MaxValue;
        // The most a file can score before the depth is taken off: every word found as well as can be.
        int bestOfAll = Scoring.Combine(query.BestSumBelow(0x4444_4444_4444_4444), k, false, 0, 0);
        ulong[] union = _dUnion;
        int sinceCheck = 0;
        for (int d = 0; d < folders; d++)
        {
            if (d == nextGone)
            {
                d = goneTo[gone++] - 1;
                nextGone = gone < goneFrom.Length ? goneFrom[gone] : int.MaxValue;
                while (nextHidden <= d) nextHidden = ++hidden < replaced.Length ? replaced[hidden] : int.MaxValue;
                continue;
            }
            if (d == nextHidden)
            {
                nextHidden = ++hidden < replaced.Length ? replaced[hidden] : int.MaxValue;
                continue;
            }
            int a = fFirst[d], b = fFirst[d + 1];
            if (a == b) continue;
            if ((d & CancellationStride) == 0 || sinceCheck > 0x4000)
            {
                ct.ThrowIfCancellationRequested();
                sinceCheck = 0;
            }

            int fileDepth = Math.Min(depth[d] + 1, byte.MaxValue);
            // With the list full and no recent uses to count, most folders are too deep for any of their
            // files to enter it, whatever their names: one comparison settles it.
            if (usage is null && bestOfAll - fileDepth * Scoring.DepthPenalty < top.LowestScore) continue;
            // A file must hold at least one word in its own name...
            ulong all = union[d];
            ulong q = found[d];
            if (k == 1)
            {
                // One word, the search that looks at the most names: the same steps without the loops over the words.
                ulong wordSig = sigs[0];
                if ((wordSig & ~all) != 0) continue;
                if (usage is not null && top.Lowest != long.MinValue)
                {
                    int uses = usage.MaxInFolder.GetValueOrDefault(d);
                    if (((long)Scoring.Combine(query.BestSumBelow(q), 1, false, fileDepth, uses) << 32) < top.Lowest) continue;
                }
                sinceCheck += b - a;
                byte[] word = query.Words[0];
                int[] points = query.Points;
                for (int f = a; f < b; f++)
                {
                    if ((wordSig & ~fSig[f]) != 0) continue;
                    int pos = fPos[f];
                    int from = normStart[pos];
                    int kind = (int)SearchQuery.Classify(norm.AsSpan(from, normStart[pos + 1] - from), word);
                    if (kind == 0) continue;
                    int id = folders + f;
                    top.Add(id, Scoring.Combine(points[Math.Max(kind, (int)(q & SearchQuery.WordMask))], 1, false, fileDepth, usage is null ? 0 : usage.Of(id)), pos);
                }
                continue;
            }
            bool any = false;
            for (int t = 0; t < k; t++) any |= (sigs[t] & ~all) == 0;
            if (!any) continue;
            // ...and every word that was not found above it.
            ulong present = (q | (q >> 1) | (q >> 2) | (q >> 3)) & query.AllWords;
            ulong need = 0;
            if (present != query.AllWords)
            {
                for (int t = 0; t < k; t++)
                    if (((present >> (t * SearchQuery.BitsPerWord)) & 1) == 0) need |= sigs[t];
                if ((need & ~all) != 0) continue;
            }
            if (top.Lowest != long.MinValue)
            {
                int uses = usage is null ? 0 : usage.MaxInFolder.GetValueOrDefault(d);
                long best = (long)Scoring.Combine(query.BestSumBelow(q), k, false, fileDepth, uses) << 32;
                if (best < top.Lowest) continue;       // no file of this folder can enter the results
            }
            sinceCheck += b - a;
            for (int f = a; f < b; f++)
            {
                ulong s = fSig[f];
                if ((need & ~s) != 0) continue;
                int pos = fPos[f];
                int from = normStart[pos];
                ulong qq = q;
                if (!query.Match(norm.AsSpan(from, normStart[pos + 1] - from), s, ref qq) || !query.Complete(qq)) continue;
                int id = folders + f;
                top.Add(id, Scoring.Combine(query.Sum(qq), k, false, fileDepth, usage is null ? 0 : usage.Of(id)), pos);
            }
        }
    }

    /// <summary>True when the word occurs, in any position, in at least one name that is not skipped.</summary>
    public bool Occurs(ReadOnlySpan<byte> word, ulong wordSig, Skips skips, CancellationToken ct)
    {
        int folders = _dParent.Length;
        int[] goneFrom = skips.GoneFrom, goneTo = skips.GoneTo, replaced = skips.ReplacedFolders;
        int gone = 0, nextGone = goneFrom.Length > 0 ? goneFrom[0] : int.MaxValue;
        int hidden = 0, nextHidden = replaced.Length > 0 ? replaced[0] : int.MaxValue;
        for (int d = 0; d < folders; d++)
        {
            if (d == nextGone)
            {
                d = goneTo[gone++] - 1;
                nextGone = gone < goneFrom.Length ? goneFrom[gone] : int.MaxValue;
                while (nextHidden <= d) nextHidden = ++hidden < replaced.Length ? replaced[hidden] : int.MaxValue;
                continue;
            }
            if ((d & CancellationStride) == 0) ct.ThrowIfCancellationRequested();
            if ((wordSig & ~_dSig[d]) == 0 && NormalizedBytes(d).IndexOf(word) >= 0) return true;
            if (d == nextHidden)
            {
                nextHidden = ++hidden < replaced.Length ? replaced[hidden] : int.MaxValue;
                continue;
            }
            if ((wordSig & ~_dUnion[d]) != 0) continue;
            for (int f = _fFirst[d]; f < _fFirst[d + 1]; f++)
                if ((wordSig & ~_fSig[f]) == 0 && NormalizedBytes(folders + f).IndexOf(word) >= 0) return true;
        }
        return false;
    }

    /// <summary>
    /// Words that a typo can be corrected to, with the number of names they occur in. Built the first
    /// time a search finds nothing, not with the index: most indexes are replaced before they need it.
    /// </summary>
    public Dictionary<string, int> Vocabulary()
    {
        var vocabulary = Volatile.Read(ref _vocabulary);
        if (vocabulary is not null) return vocabulary;
        lock (_lazy)
        {
            if (_vocabulary is not null) return _vocabulary;
            vocabulary = [];
            int count = Count;
            for (int p = 0; p < count; p++)
                Correction.CountWords(_norm.AsSpan(_normStart[p], _normStart[p + 1] - _normStart[p]), vocabulary);
            Volatile.Write(ref _vocabulary, vocabulary);
            return vocabulary;
        }
    }

    public static ulong[] RentFound(int folders) => ArrayPool<ulong>.Shared.Rent(Math.Max(folders, 1));

    public static void ReturnFound(ulong[] found) => ArrayPool<ulong>.Shared.Return(found);
}

/// <summary>
/// Collects entries for a <see cref="BaseIndex"/>. A parent must be added before its children; the
/// order of adding is the position of the entries. The caller checks what else it needs.
/// </summary>
internal sealed class BaseBuilder
{
    int[] _parent;
    bool[] _isDir;
    ulong[] _sig;
    int[] _normStart;
    int[] _origStart;
    ByteBuffer _norm;
    ByteBuffer _orig;
    CharBuffer _scratch = new(64);
    int _count, _folders;

    /// <param name="capacity">Entries expected. With the exact number nothing is copied when the index is built.</param>
    /// <param name="textBytes">Bytes of names expected, as stored; a little room is added.</param>
    /// <param name="normalizedBytes">Bytes of normalized names expected, when known apart.</param>
    public BaseBuilder(int capacity = 0, long textBytes = 0, long normalizedBytes = -1)
    {
        capacity = Math.Max(capacity, 4);
        if (normalizedBytes < 0) normalizedBytes = textBytes;
        _parent = new int[capacity];
        _isDir = new bool[capacity];
        _sig = new ulong[capacity];
        _normStart = new int[capacity + 1];
        _origStart = new int[capacity + 1];
        _norm = new ByteBuffer(Room(normalizedBytes));
        _orig = new ByteBuffer(Room(textBytes));

        static int Room(long bytes) => (int)Math.Min(bytes + bytes / 16 + 64, Array.MaxLength / 2);
    }

    public int Count => _count;

    public int Add(string name, int parent, bool isDirectory) => Add(name.AsSpan(), parent, isDirectory);

    /// <summary>Adds an entry by name and returns its position.</summary>
    public int Add(ReadOnlySpan<char> name, int parent, bool isDirectory)
    {
        int id = Reserve(parent, isDirectory);
        var orig = _orig.Reserve(EntryText.MaxEncodedLength(name.Length));
        _orig.Advance(EntryText.Encode(name, orig));

        _scratch.Clear();
        TextNormalizer.Append(name, ref _scratch);
        var normalized = _scratch.Written;
        _sig[id] = EntryText.Signature(normalized);
        var norm = _norm.Reserve(EntryText.MaxEncodedLength(normalized.Length));
        _norm.Advance(EntryText.Encode(normalized, norm));
        return id;
    }

    /// <summary>Adds an entry whose text is already in stored form, as another index holds it.</summary>
    public int Add(ReadOnlySpan<byte> original, ReadOnlySpan<byte> normalized, ulong signature, int parent, bool isDirectory)
    {
        int id = Reserve(parent, isDirectory);
        _orig.Add(original);
        _norm.Add(normalized);
        _sig[id] = signature;
        return id;
    }

    int Reserve(int parent, bool isDirectory)
    {
        if (parent < -1 || parent >= _count) throw new ArgumentOutOfRangeException(nameof(parent));
        if (parent >= 0 && !_isDir[parent]) throw new ArgumentException("Only a folder can have children.", nameof(parent));
        if (parent < 0 && !isDirectory) throw new ArgumentException("A root must be a folder.", nameof(isDirectory));
        if (_count == _parent.Length) Grow();
        int id = _count++;
        _parent[id] = parent;
        _isDir[id] = isDirectory;
        _normStart[id] = _norm.Length;
        _origStart[id] = _orig.Length;
        if (isDirectory) _folders++;
        return id;
    }

    void Grow()
    {
        long wanted = Math.Max((long)_parent.Length * 2, 256);
        if (wanted >= Array.MaxLength) wanted = Array.MaxLength - 1;
        if (wanted <= _parent.Length) throw new InvalidOperationException("Too many entries.");
        int size = (int)wanted;
        Array.Resize(ref _parent, size);
        Array.Resize(ref _isDir, size);
        Array.Resize(ref _sig, size);
        Array.Resize(ref _normStart, size + 1);
        Array.Resize(ref _origStart, size + 1);
    }

    /// <summary>Creates the index. The builder cannot be used afterwards.</summary>
    public BaseIndex Build()
    {
        int n = _count, nd = _folders, nf = n - nd;
        int[] parent = _parent;
        bool[] isDir = _isDir;
        _normStart[n] = _norm.Length;
        _origStart[n] = _orig.Length;
        var normStart = _normStart;
        var origStart = _origStart;
        if (normStart.Length != n + 1)
        {
            Array.Resize(ref normStart, n + 1);
            Array.Resize(ref origStart, n + 1);
        }
        _normStart = _origStart = [];

        // Folders directly inside each folder, as linked lists in the order they were added.
        var firstChild = new int[n + 1];        // slot 0 is "no parent"
        var nextSibling = new int[n];
        Array.Fill(firstChild, -1);
        for (int e = n - 1; e >= 0; e--)
        {
            if (!isDir[e]) continue;
            int slot = parent[e] + 1;
            nextSibling[e] = firstChild[slot];
            firstChild[slot] = e;
        }

        // Number the folders so that each is followed by everything below it.
        var folderOf = new int[n];              // position -> folder number
        var dPos = new int[nd];
        var stack = new Stack<int>();
        var level = new List<int>();
        for (int e = firstChild[0]; e >= 0; e = nextSibling[e]) level.Add(e);
        for (int i = level.Count - 1; i >= 0; i--) stack.Push(level[i]);
        int next = 0;
        while (stack.TryPop(out int e))
        {
            folderOf[e] = next;
            dPos[next++] = e;
            level.Clear();
            for (int c = firstChild[e + 1]; c >= 0; c = nextSibling[c]) level.Add(c);
            for (int i = level.Count - 1; i >= 0; i--) stack.Push(level[i]);
        }
        firstChild = nextSibling = [];

        var dParent = new int[nd];
        var dEnd = new int[nd];
        var dDepth = new byte[nd];
        var dSig = new ulong[nd];
        var dUnion = new ulong[nd];
        var fFirst = new int[nd + 1];
        for (int d = 0; d < nd; d++)
        {
            int e = dPos[d];
            int p = parent[e] < 0 ? -1 : folderOf[parent[e]];
            dParent[d] = p;
            dDepth[d] = p < 0 ? (byte)0 : (byte)Math.Min(dDepth[p] + 1, byte.MaxValue);
            dSig[d] = _sig[e];
            dEnd[d] = 1;
        }
        for (int d = nd - 1; d >= 0; d--)
        {
            if (dParent[d] >= 0) dEnd[dParent[d]] += dEnd[d];
            dEnd[d] += d;
        }

        var fSig = new ulong[nf];
        var fPos = new int[nf];
        for (int e = 0; e < n; e++)
            if (!isDir[e]) fFirst[folderOf[parent[e]] + 1]++;
        for (int d = 0; d < nd; d++) fFirst[d + 1] += fFirst[d];
        var cursor = new int[nd];
        Array.Copy(fFirst, cursor, nd);
        for (int e = 0; e < n; e++)
        {
            if (isDir[e]) continue;
            int d = folderOf[parent[e]];
            int f = cursor[d]++;
            fPos[f] = e;
            fSig[f] = _sig[e];
            dUnion[d] |= _sig[e];
        }

        var index = new BaseIndex(dParent, dEnd, dDepth, dSig, dUnion, dPos, fFirst, fSig, fPos, normStart, origStart,
            _norm.ToArrayAndRelease(exact: false), _orig.ToArrayAndRelease(exact: false));
        _parent = [];
        _isDir = [];
        _sig = [];
        _count = _folders = 0;
        return index;
    }
}
