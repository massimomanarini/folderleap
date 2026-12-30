namespace FolderLeap.Core;

/// <summary>Turns the parts of a path into one line that fits a given width.</summary>
public static class PathDisplay
{
    public const string Separator = " \u203A ";     // single right-pointing angle quotation mark
    public const string Ellipsis = "\u2026";

    /// <summary>
    /// Joins the parts. When the line is longer than <paramref name="maxChars"/> the middle is replaced by
    /// an ellipsis: the last part (the item itself) always stays, then the first, then as many of the
    /// parts closest to the item as fit.
    /// </summary>
    public static string Compose(IReadOnlyList<string> parts, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0) return "";
        string full = string.Join(Separator, parts);
        if (full.Length <= maxChars || parts.Count <= 2) return full;

        string last = parts[^1];
        string head = parts[0] + Separator + Ellipsis;
        int budget = maxChars - head.Length - Separator.Length - last.Length;
        if (budget < 0) return Ellipsis + Separator + last;

        int firstKept = parts.Count - 1;
        while (firstKept - 1 > 0)
        {
            int cost = parts[firstKept - 1].Length + Separator.Length;
            if (cost > budget) break;
            budget -= cost;
            firstKept--;
        }
        return head + Separator + string.Join(Separator, parts.Skip(firstKept));
    }
}
