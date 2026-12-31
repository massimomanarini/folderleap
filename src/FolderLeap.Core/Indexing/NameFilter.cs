using System.IO.Enumeration;

namespace FolderLeap.Core;

/// <summary>
/// Names left out of the index. A pattern is a file or folder name where * stands for any text
/// and ? for one character; case does not matter. An excluded folder is not entered.
/// </summary>
public sealed class NameFilter
{
    public static NameFilter None { get; } = new([]);

    readonly string[] _patterns;

    public NameFilter(IEnumerable<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        _patterns = patterns.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToArray();
    }

    /// <summary>Identifies this set of patterns: two filters with the same signature exclude the same names.</summary>
    public string Signature => string.Join('\n', _patterns).ToLowerInvariant();

    public bool IsExcluded(ReadOnlySpan<char> name)
    {
        foreach (var pattern in _patterns)
            if (FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true)) return true;
        return false;
    }
}
