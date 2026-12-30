namespace FolderLeap.Core;

/// <summary>Answers "is this path that folder, or something inside it?" without touching the disk.</summary>
public static class PathScope
{
    /// <summary>
    /// True when <paramref name="path"/> is <paramref name="folder"/> itself or lies inside it. A sibling whose
    /// name merely starts the same way ("data-old" next to "data") is not inside. Both paths must be absolute.
    /// </summary>
    /// <param name="ignoreCase">Null: as the file system of this platform does (ignored on Windows only).</param>
    public static bool Contains(string folder, string path, bool? ignoreCase = null)
    {
        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(path)) return false;
        var comparison = ignoreCase ?? OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var container = Path.TrimEndingDirectorySeparator(folder.AsSpan());
        var candidate = Path.TrimEndingDirectorySeparator(path.AsSpan());
        if (!candidate.StartsWith(container, comparison)) return false;
        if (candidate.Length == container.Length) return true;
        // A drive root keeps its separator ("C:\"): then whatever follows is inside.
        if (container.Length > 0 && IsSeparator(container[^1])) return true;
        return IsSeparator(candidate[container.Length]);
    }

    static bool IsSeparator(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;
}
