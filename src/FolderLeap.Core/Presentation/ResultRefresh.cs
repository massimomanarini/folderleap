namespace FolderLeap.Core;

/// <summary>
/// What to do with the rows on screen when the index changes by itself while the user is looking at them
/// (a first indexing that goes on, a folder that was read again).
/// </summary>
public static class ResultRefresh
{
    /// <summary>
    /// The rows to show after such a change. The first <paramref name="frozenCount"/> rows stay exactly
    /// as they are, in the same places: they are the selected row and everything above it, so the row
    /// the user is about to act on never moves and never changes under their hands. The rows below are
    /// replaced by the fresh results, in their order, without the ones already shown above.
    /// A frozen row that no longer exists stays until the next search typed by the user.
    /// Returns <paramref name="shown"/> itself when nothing would change, so nothing is redrawn.
    /// </summary>
    public static IReadOnlyList<ResultItem> Merge(IReadOnlyList<ResultItem> shown, IReadOnlyList<ResultItem> fresh, int frozenCount, int max)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(fresh);
        frozenCount = Math.Clamp(frozenCount, 0, shown.Count);
        var merged = new List<ResultItem>(Math.Max(shown.Count, fresh.Count));
        var seen = new HashSet<(string, bool)>();
        for (int i = 0; i < frozenCount; i++)
        {
            merged.Add(shown[i]);
            seen.Add((shown[i].FullPath, shown[i].IsDirectory));
        }
        foreach (var row in fresh)
        {
            if (merged.Count >= Math.Max(max, frozenCount)) break;
            if (seen.Add((row.FullPath, row.IsDirectory))) merged.Add(row);
        }
        if (merged.Count != shown.Count) return merged;
        for (int i = 0; i < merged.Count; i++)
            if (!Same(merged[i], shown[i])) return merged;
        return shown;
    }

    public static bool Same(ResultItem a, ResultItem b) =>
        a.IsDirectory == b.IsDirectory && string.Equals(a.FullPath, b.FullPath, StringComparison.Ordinal);

    /// <summary>
    /// The folders worth reading again for a search: the first folders among the results and the folders
    /// of the first files, at most <paramref name="max"/>, without repetitions.
    /// </summary>
    public static List<string> FoldersToFreshen(IReadOnlyList<ResultItem> rows, int max = 3)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var folders = new List<string>();
        foreach (var row in rows)
        {
            if (folders.Count >= max) break;
            string? folder = row.IsDirectory ? row.FullPath : Path.GetDirectoryName(row.FullPath);
            if (!string.IsNullOrEmpty(folder) && !folders.Contains(folder)) folders.Add(folder);
        }
        return folders;
    }
}
