using System.IO.Enumeration;

namespace FolderLeap.Core;

/// <summary>
/// What is left out of the index. Two kinds of rule:
/// names, valid everywhere: a file or folder name where * stands for any text and ? for one character;
/// and folders of one archive, given by their path below the archive folder ("Windows\Temp"), where each
/// part of the path may use * and ? in the same way ("Users\*\AppData\Local").
/// Case does not matter. An excluded folder is not entered.
/// </summary>
public sealed class NameFilter
{
    public static NameFilter None { get; } = new([]);

    static readonly char[] Separators = ['\\', '/'];

    readonly string[] _patterns;
    readonly string[][] _folders;

    public NameFilter(IEnumerable<string> patterns, IEnumerable<string>? folders = null)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        _patterns = patterns.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToArray();
        _folders = (folders ?? [])
            .Select(f => (f ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(parts => parts.Length > 0)
            .ToArray();
    }

    /// <summary>The same names, with the folders left out of one archive.</summary>
    public NameFilter WithFolders(IEnumerable<string>? folders) => new(_patterns, folders);

    /// <summary>Identifies this set of rules: two filters with the same signature exclude the same entries.</summary>
    public string Signature
    {
        get
        {
            string names = string.Join('\n', _patterns).ToLowerInvariant();
            // Without folders the text is the one version 0.1.1 wrote in its files.
            return _folders.Length == 0 ? names : names + "\n\\\n" + string.Join('\n', _folders.Select(f => string.Join('\\', f))).ToLowerInvariant();
        }
    }

    public bool HasFolders => _folders.Length > 0;

    /// <summary>True when the name is excluded wherever it is.</summary>
    public bool IsExcluded(ReadOnlySpan<char> name)
    {
        foreach (var pattern in _patterns)
            if (FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true)) return true;
        return false;
    }

    /// <summary>
    /// The rules for what is directly inside one folder, given the names from the archive folder down to
    /// it: the last parts of the folder rules that apply there. Null when there are none, which is the
    /// usual case.
    /// </summary>
    public List<string>? RulesInside(IReadOnlyList<string> folderPath)
    {
        List<string>? rules = null;
        foreach (var folder in _folders)
        {
            if (folder.Length != folderPath.Count + 1) continue;
            bool matches = true;
            for (int i = 0; matches && i < folderPath.Count; i++)
                matches = FileSystemName.MatchesSimpleExpression(folder[i], folderPath[i], ignoreCase: true);
            if (matches) (rules ??= []).Add(folder[^1]);
        }
        return rules;
    }

    public static bool Matches(List<string>? rules, ReadOnlySpan<char> name)
    {
        if (rules is null) return false;
        foreach (var rule in rules)
            if (FileSystemName.MatchesSimpleExpression(rule, name, ignoreCase: true)) return true;
        return false;
    }

    /// <summary>
    /// True when the entry with this path below the archive folder is left out: by its name, or because
    /// the path is one of the excluded folders. What is above it is not looked at.
    /// </summary>
    public bool IsExcludedEntry(IReadOnlyList<string> path)
    {
        if (path.Count == 0) return false;
        if (IsExcluded(path[^1])) return true;
        foreach (var folder in _folders)
        {
            if (folder.Length != path.Count) continue;
            bool matches = true;
            for (int i = 0; matches && i < folder.Length; i++)
                matches = FileSystemName.MatchesSimpleExpression(folder[i], path[i], ignoreCase: true);
            if (matches) return true;
        }
        return false;
    }

    /// <summary>True when the entry, or any folder above it, is left out.</summary>
    public bool IsExcludedPath(IReadOnlyList<string> path)
    {
        foreach (var name in path)
            if (IsExcluded(name)) return true;
        foreach (var folder in _folders)
        {
            if (folder.Length > path.Count) continue;
            bool matches = true;
            for (int i = 0; matches && i < folder.Length; i++)
                matches = FileSystemName.MatchesSimpleExpression(folder[i], path[i], ignoreCase: true);
            if (matches) return true;
        }
        return false;
    }
}
