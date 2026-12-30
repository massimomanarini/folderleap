namespace FolderLeap.Core;

// Typo correction. Used only when a search finds nothing.
public sealed partial class NameIndex
{
    /// <summary>
    /// Words that a typo can be corrected to, with the number of names they occur in:
    /// letters only, between <see cref="Scoring.CorrectionMinLength"/> and
    /// <see cref="Scoring.CorrectionMaxLength"/> characters. Codes and numbers are left out on purpose.
    /// </summary>
    Dictionary<string, int> BuildVocabulary()
    {
        var vocabulary = new Dictionary<string, int>();
        var lookup = vocabulary.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < Count; i++)
        {
            var name = NormalizedName(i);
            foreach (var range in name.Split(' '))
            {
                var word = name[range];
                if (!IsCorrectable(word)) continue;
                lookup.TryGetValue(word, out int occurrences);
                lookup[word] = occurrences + 1;
            }
        }
        return vocabulary;
    }

    static bool IsCorrectable(ReadOnlySpan<char> word)
    {
        if (word.Length < Scoring.CorrectionMinLength || word.Length > Scoring.CorrectionMaxLength) return false;
        foreach (char c in word) if (char.IsDigit(c)) return false;
        return true;
    }

    /// <summary>
    /// Replaces each query word that occurs nowhere in the index with the closest known word
    /// (Damerau-Levenshtein distance 1, or 2 for long words). Returns the corrected query,
    /// or null when there is nothing to correct.
    /// </summary>
    public string? Correct(string query, CancellationToken ct = default)
    {
        var words = ParseQuery(query);
        bool changed = false;
        for (int t = 0; t < words.Length; t++)
        {
            string word = words[t];
            if (!IsCorrectable(word) || OccursSomewhere(word, ct)) continue;

            int limit = word.Length >= Scoring.CorrectionTwoErrorsFromLength ? 2 : 1;
            int bestDistance = limit + 1, bestOccurrences = 0, seen = 0;
            string? best = null;
            foreach (var (candidate, occurrences) in _vocabulary)
            {
                if ((++seen & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
                if (Math.Abs(candidate.Length - word.Length) > limit) continue;
                int distance = Distance(word, candidate);
                if (distance > limit) continue;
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

    /// <summary>True when the word occurs, in any position, in at least one name.</summary>
    bool OccursSomewhere(ReadOnlySpan<char> word, CancellationToken ct)
    {
        ulong wordSig = Signature(word);
        for (int i = 0; i < Count; i++)
        {
            if ((i & CancellationStride) == 0) ct.ThrowIfCancellationRequested();
            if ((wordSig & ~_sig[i]) != 0) continue;
            if (NormalizedName(i).IndexOf(word) >= 0) return true;
        }
        return false;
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
