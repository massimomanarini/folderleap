using System.Text;

namespace FolderLeap.Core;

/// <summary>A query ready to be compared with names: its words as stored bytes, with their signatures.</summary>
internal sealed class SearchQuery
{
    public const int BitsPerWord = 4;          // one MatchKind per query word, packed in a ulong
    public const ulong WordMask = 0xF;
    const ulong LowBits = 0x1111_1111_1111_1111;

    public readonly string[] Text;
    public readonly byte[][] Words;
    public readonly ulong[] Sigs;
    public readonly int Count;
    /// <summary>The lowest bit of every word in use: all set in "present" means every word was found.</summary>
    public readonly ulong AllWords;
    public readonly int[] Points = new int[5];

    public SearchQuery(string[] words)
    {
        Text = words;
        Count = words.Length;
        Words = new byte[Count][];
        Sigs = new ulong[Count];
        for (int t = 0; t < Count; t++)
        {
            Words[t] = EntryText.NormalizedBytes(words[t]);
            Sigs[t] = EntryText.Signature(words[t]);
        }
        for (int r = 0; r < Points.Length; r++) Points[r] = Scoring.Points((MatchKind)r);
        AllWords = Count == NameIndex.MaxQueryWords ? LowBits : LowBits & ((1UL << (Count * BitsPerWord)) - 1);
    }

    /// <summary>Adds what this name gives to the words found so far. Returns false when the name holds none of them.</summary>
    public bool Match(ReadOnlySpan<byte> name, ulong sig, ref ulong found)
    {
        bool own = false;
        var sigs = Sigs;
        for (int t = 0; t < sigs.Length; t++)
        {
            if ((sigs[t] & ~sig) != 0) continue;        // a character is missing: cannot match
            ulong kind = (ulong)Classify(name, Words[t]);
            if (kind == 0) continue;
            own = true;
            int shift = t * BitsPerWord;
            if (kind > ((found >> shift) & WordMask)) found = (found & ~(WordMask << shift)) | (kind << shift);
        }
        return own;
    }

    /// <summary>True when every word was found, in the name or above it.</summary>
    public bool Complete(ulong found) => ((found | (found >> 1) | (found >> 2) | (found >> 3)) & AllWords) == AllWords;

    public int Sum(ulong found)
    {
        int sum = 0;
        for (int t = 0; t < Count; t++) sum += Points[(int)((found >> (t * BitsPerWord)) & WordMask)];
        return sum;
    }

    /// <summary>
    /// The most points a file can reach in a folder where <paramref name="found"/> was found above it. A
    /// name can be the whole name for one word only; every other word is at best a whole word of it, or
    /// what was found above. Used to leave out folders that cannot enter the results.
    /// </summary>
    public int BestSumBelow(ulong found)
    {
        int whole = Points[(int)MatchKind.WholeWord];
        int sum = Points[(int)MatchKind.WholeName] - whole;
        for (int t = 0; t < Count; t++) sum += Math.Max(whole, Points[(int)((found >> (t * BitsPerWord)) & WordMask)]);
        return sum;
    }

    /// <summary>Best way <paramref name="word"/> occurs in the normalized <paramref name="name"/>.</summary>
    public static MatchKind Classify(ReadOnlySpan<byte> name, ReadOnlySpan<byte> word)
    {
        var best = MatchKind.None;
        int from = 0;
        while (true)
        {
            int p = name[from..].IndexOf(word);
            if (p < 0) return best;
            p += from;
            bool begins = p == 0 || name[p - 1] == (byte)' ';
            bool ends = p + word.Length == name.Length || name[p + word.Length] == (byte)' ';
            if (begins && ends) return word.Length == name.Length ? MatchKind.WholeName : MatchKind.WholeWord;
            if (begins) best = MatchKind.WordPrefix;
            else if (best == MatchKind.None) best = MatchKind.Inside;
            from = p + 1;
        }
    }
}

/// <summary>An entry found by a search, before it becomes a <see cref="Hit"/>.</summary>
/// <param name="Id">The entry, as the part of the index that found it numbers it.</param>
/// <param name="Position">Place in that part of the index: with equal scores the lower comes first.</param>
internal readonly record struct Candidate(int Id, int Score, int Position);

/// <summary>Keeps the best entries seen so far: higher score first, then lower position.</summary>
internal sealed class TopHits(int limit)
{
    readonly PriorityQueue<Candidate, long> _queue = new(Math.Min(limit, 1024));
    long _lowest = long.MinValue;
    int _lowestScore = int.MinValue;

    /// <summary>
    /// With the list full, an entry enters only when <c>score * 2^32 - position</c> is above this.
    /// Before that it is the smallest number there is.
    /// </summary>
    public long Lowest => _lowest;

    /// <summary>
    /// With the list full, the score of the last entry in it: an entry with a lower score cannot enter,
    /// one with the same score only if its position is lower. Before that it is the smallest number there is.
    /// </summary>
    public int LowestScore => _lowestScore;

    public void Add(int id, int score, int position)
    {
        long key = ((long)score << 32) - position;
        if (_queue.Count < limit)
        {
            _queue.Enqueue(new Candidate(id, score, position), key);
            if (_queue.Count == limit) NoteLowest();
        }
        else if (key > _lowest)
        {
            _queue.DequeueEnqueue(new Candidate(id, score, position), key);
            NoteLowest();
        }
    }

    void NoteLowest()
    {
        _queue.TryPeek(out var last, out _lowest);
        _lowestScore = last.Score;
    }

    /// <summary>The entries kept, best first. The object is empty afterwards.</summary>
    public List<Candidate> TakeSorted()
    {
        var result = new List<Candidate>(_queue.Count);
        while (_queue.TryDequeue(out var candidate, out _)) result.Add(candidate);
        result.Reverse();
        _lowest = long.MinValue;
        _lowestScore = int.MinValue;
        return result;
    }
}

/// <summary>Recent uses of some entries of one index: sparse, because only a few entries have any.</summary>
internal sealed class UsageBoost
{
    /// <summary>Uses by entry id.</summary>
    public readonly Dictionary<int, int> ByEntry = [];
    /// <summary>For a folder, the most uses any file directly inside it has: needed to know what a file there can score at most.</summary>
    public readonly Dictionary<int, int> MaxInFolder = [];

    public int Of(int id) => ByEntry.GetValueOrDefault(id);

    public void Add(int id, int uses, int folderOfFile)
    {
        if (uses == 0) return;
        ByEntry[id] = uses;
        if (folderOfFile >= 0 && uses > MaxInFolder.GetValueOrDefault(folderOfFile)) MaxInFolder[folderOfFile] = uses;
    }
}

/// <summary>Typo correction, shared by every kind of index: see <see cref="NameIndex.Correct"/>.</summary>
internal static class Correction
{
    public static bool IsCorrectable(ReadOnlySpan<char> word)
    {
        if (word.Length < Scoring.CorrectionMinLength || word.Length > Scoring.CorrectionMaxLength) return false;
        foreach (char c in word) if (char.IsDigit(c)) return false;
        return true;
    }

    /// <summary>Adds (or with -1 takes away) the correctable words of a normalized name.</summary>
    public static void CountWords(ReadOnlySpan<byte> normalized, Dictionary<string, int> vocabulary, int change = 1)
    {
        if (normalized.Length < Scoring.CorrectionMinLength) return;
        var lookup = vocabulary.GetAlternateLookup<ReadOnlySpan<char>>();
        Span<char> buffer = stackalloc char[Scoring.CorrectionMaxLength];
        int from = 0;
        while (from < normalized.Length)
        {
            int length = normalized[from..].IndexOf((byte)' ');
            if (length < 0) length = normalized.Length - from;
            var bytes = normalized.Slice(from, length);
            from += length + 1;
            // In bytes a word is at least as long as in characters: one that is too short here is too short.
            if (length < Scoring.CorrectionMinLength || length > Scoring.CorrectionMaxLength * 3) continue;
            scoped ReadOnlySpan<char> word;
            if (length <= buffer.Length && Ascii.IsValid(bytes))
            {
                bool digit = false;
                for (int i = 0; i < length; i++)
                {
                    byte b = bytes[i];
                    digit |= (uint)(b - '0') <= 9;
                    buffer[i] = (char)b;
                }
                if (digit) continue;
                word = buffer[..length];
            }
            else
            {
                Span<char> decoded = new char[length];
                word = decoded[..EntryText.Decode(bytes, decoded)];
                if (!IsCorrectable(word)) continue;
            }
            lookup.TryGetValue(word, out int occurrences);
            lookup[word] = occurrences + change;
        }
    }

    /// <summary>
    /// Replaces each query word that occurs nowhere with the closest known word (Damerau-Levenshtein
    /// distance 1, or 2 for long words). Returns the corrected query, or null when there is nothing to correct.
    /// </summary>
    /// <param name="occurs">True when the word occurs, in any position, in at least one name.</param>
    /// <param name="vocabularies">
    /// Known words with the number of names they occur in. The same word may come more than once, also
    /// with a negative number (names that are no longer there): the numbers are added up.
    /// </param>
    public static string? Correct(string query, Func<SearchQuery, int, bool> occurs,
        IReadOnlyList<IEnumerable<KeyValuePair<string, int>>> vocabularies, CancellationToken ct)
    {
        var words = NameIndex.ParseQuery(query);
        if (words.Length == 0) return null;
        var parsed = new SearchQuery(words);
        bool changed = false;
        Dictionary<string, (int Distance, int Occurrences)>? near = null;
        for (int t = 0; t < words.Length; t++)
        {
            string word = words[t];
            if (!IsCorrectable(word) || occurs(parsed, t)) continue;

            int limit = word.Length >= Scoring.CorrectionTwoErrorsFromLength ? 2 : 1;
            (near ??= []).Clear();
            int seen = 0;
            foreach (var vocabulary in vocabularies)
            {
                foreach (var (candidate, occurrences) in vocabulary)
                {
                    if ((++seen & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
                    if (Math.Abs(candidate.Length - word.Length) > limit) continue;
                    if (near.TryGetValue(candidate, out var known))
                    {
                        near[candidate] = (known.Distance, known.Occurrences + occurrences);
                        continue;
                    }
                    int distance = Distance(word, candidate);
                    if (distance <= limit) near[candidate] = (distance, occurrences);
                }
            }
            int bestDistance = limit + 1, bestOccurrences = 0;
            string? best = null;
            foreach (var (candidate, (distance, occurrences)) in near)
            {
                if (occurrences <= 0) continue;
                // Closest first, then most frequent, then alphabetical: the result never depends on scan order.
                bool better = distance < bestDistance
                    || (distance == bestDistance && (occurrences > bestOccurrences
                        || (occurrences == bestOccurrences && string.CompareOrdinal(candidate, best) < 0)));
                if (better) { bestDistance = distance; bestOccurrences = occurrences; best = candidate; }
            }
            if (best is null) continue;
            words[t] = best;
            changed = true;
        }
        return changed ? string.Join(' ', words) : null;
    }

    /// <summary>Damerau-Levenshtein (optimal string alignment): insertion, deletion, substitution, transposition.</summary>
    static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        // Both sides are at most CorrectionMaxLength + 2 long, so the stack use is bounded.
        Span<int> prevPrev = stackalloc int[b.Length + 1];
        Span<int> prev = stackalloc int[b.Length + 1];
        Span<int> cur = stackalloc int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int d = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d = Math.Min(d, prevPrev[j - 2] + 1);
                cur[j] = d;
            }
            var swap = prevPrev;
            prevPrev = prev;
            prev = cur;
            cur = swap;
        }
        return prev[b.Length];
    }
}
