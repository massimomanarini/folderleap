namespace FolderLeap.Core;

/// <summary>One row of the search window: what to show and the real path to act on.</summary>
public sealed record ResultItem(string Name, string FullPath, bool IsDirectory, IReadOnlyList<string> DisplayParts);

/// <summary>Rows for a query, and the query actually used when typos were corrected.</summary>
public sealed record ResultList(IReadOnlyList<ResultItem> Items, string? CorrectedQuery);

/// <summary>Turns search hits and folder listings into rows. No user interface code: it is tested in Core.</summary>
public static class ResultBuilder
{
    /// <summary>Searches one view. The root label is shown only when there is more than one root.</summary>
    public static ResultList Search(CatalogView view, string query, int max, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        var result = view.Index.SearchWithCorrection(query, max, default, ct);
        bool showRoot = view.RootCount > 1;
        var items = new List<ResultItem>(result.Hits.Count);
        foreach (var hit in result.Hits)
            items.Add(new ResultItem(
                view.Index.GetName(hit.Id),
                view.FullPathOf(hit.Id),
                view.Index.IsDirectory(hit.Id),
                view.DisplayPartsOf(hit.Id, showRoot)));
        return new ResultList(items, result.CorrectedQuery);
    }

    /// <summary>Reads a folder now and returns its content as rows. I/O errors are not caught.</summary>
    public static List<ResultItem> FolderContent(DirectoryScanner scanner, string folderPath)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        var items = new List<ResultItem>();
        foreach (var entry in scanner.ListFolder(folderPath))
            items.Add(new ResultItem(entry.Name, Path.Join(folderPath, entry.Name), entry.IsDirectory, [entry.Name]));
        return items;
    }
}
