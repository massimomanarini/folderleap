using System.IO.Enumeration;

namespace FolderLeap.Core;

/// <summary>
/// Folders that are worth leaving out when a whole drive, or a folder that contains the Windows or user
/// profile folders, becomes an archive: they change all day long, hold nothing a person looks for, and
/// on a system disk they are most of the work of keeping the index up to date.
///
/// This is plain data, not behaviour: the list is proposed when an archive is added, shown in Settings
/// and editable there like any other exclusion. Only locations of Windows itself are listed, by the
/// names Windows gives them; no program is named. The caches of browsers and of other programs are
/// covered because Windows gives every program the same place for data that stays on the PC
/// (AppData\Local): leaving that out covers them all, whatever the program.
/// </summary>
public static class SuggestedExclusions
{
    /// <summary>Paths below the root of a drive. Each part may use * and ?, as in <see cref="NameFilter"/>.</summary>
    public static readonly IReadOnlyList<string> WindowsLocations =
    [
        @"Windows\Temp",                    // temporary files of the system
        @"Windows\Prefetch",                // start-up traces, rewritten at every program start
        @"Windows\SoftwareDistribution",    // downloads of Windows Update
        @"Windows\Logs",
        @"Windows\WinSxS",                  // the component store: several hundred thousand system files
        @"Windows\servicing",
        @"Windows\Installer",
        @"ProgramData\Microsoft\Windows\WER",   // error reports
        @"ProgramData\Microsoft\Search",        // the index of Windows Search
        @"Users\*\AppData\Local",           // per-user data that stays on this PC: temporary files, caches of every program
        @"Users\*\AppData\LocalLow",
    ];

    static readonly char[] Separators = ['\\', '/'];

    /// <summary>
    /// The folders to propose for an archive, as paths below the archive folder; empty for an archive
    /// that does not contain any of the locations.
    /// </summary>
    /// <param name="directoryExists">
    /// When given, a location is proposed only if it is there: asked for the part of the path before any *.
    /// </param>
    public static List<string> For(string archivePath, Func<string, bool>? directoryExists = null)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(archivePath)) return result;
        var parts = PartsBelowDrive(archivePath);
        if (parts is null) return result;
        foreach (var location in WindowsLocations)
        {
            var pattern = location.Split('\\');
            if (parts.Length >= pattern.Length) continue;       // the archive is that folder, or inside it
            bool inside = true;
            for (int i = 0; inside && i < parts.Length; i++)
                inside = FileSystemName.MatchesSimpleExpression(pattern[i], parts[i], ignoreCase: true);
            if (!inside) continue;
            var below = pattern[parts.Length..];
            if (directoryExists is not null)
            {
                int known = Array.FindIndex(below, p => p.Contains('*') || p.Contains('?'));
                var certain = known < 0 ? below : below[..known];
                if (certain.Length > 0 && !directoryExists(Path.Join(archivePath, string.Join(Path.DirectorySeparatorChar, certain)))) continue;
            }
            result.Add(string.Join('\\', below));
        }
        return result;
    }

    /// <summary>
    /// As <see cref="For"/>, looking at the disk to propose only what is there. The disk is asked on a
    /// thread of its own, because a drive that does not answer would keep the caller waiting for ever:
    /// after <paramref name="patience"/> nothing is proposed.
    /// </summary>
    public static List<string> ForDisk(string archivePath, TimeSpan patience)
    {
        if (For(archivePath).Count == 0) return [];      // nothing to look for: the disk is not touched
        List<string>? found = null;
        var thread = new Thread(() =>
        {
            try
            {
                found = For(archivePath, Directory.Exists);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                found = [];
            }
        })
        {
            IsBackground = true,
            Name = "FolderLeap suggestions",
        };
        thread.Start();
        return thread.Join(patience) ? found ?? [] : [];
    }

    /// <summary>The proposed folders that the archive does not leave out yet.</summary>
    public static List<string> Missing(RootConfig root, IEnumerable<string> proposed)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(proposed);
        return proposed.Where(s => !root.ExcludeFolders.Contains(s, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>The names of the folders from the root of the drive down to the path; null when the path has no drive.</summary>
    static string[]? PartsBelowDrive(string path)
    {
        path = path.Trim();
        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':')
            return path[2..].Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        return null;        // a network share or a path of another system: nothing of Windows is expected there
    }
}

/// <summary>The exclusions as the Settings window shows them: text, one per line.</summary>
public static class ExclusionText
{
    static readonly char[] Separators = ['\\', '/'];

    public static string ToText(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);

    /// <summary>Names typed one per line: without empty lines, spaces around and repetitions.</summary>
    public static List<string> ParseNames(string? text)
    {
        var result = new List<string>();
        foreach (var line in (text ?? "").Split('\n'))
        {
            string name = line.Trim().Trim('"').Trim();
            if (name.Length > 0 && !result.Contains(name, StringComparer.OrdinalIgnoreCase)) result.Add(name);
        }
        return result;
    }

    /// <summary>
    /// Folders typed one per line, as paths below the archive folder. A complete path that lies inside the
    /// archive, as copied from Explorer, is accepted and shortened.
    /// </summary>
    public static List<string> ParseFolders(string? text, string archivePath)
    {
        var result = new List<string>();
        string root = Path.TrimEndingDirectorySeparator((archivePath ?? "").Trim());
        foreach (var name in ParseNames(text))
        {
            string folder = name;
            if (root.Length > 0 && folder.Length > root.Length && folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && (Array.IndexOf(Separators, folder[root.Length]) >= 0 || Array.IndexOf(Separators, root[^1]) >= 0))
                folder = folder[root.Length..];
            folder = string.Join('\\', folder.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            if (folder.Length > 0 && !result.Contains(folder, StringComparer.OrdinalIgnoreCase)) result.Add(folder);
        }
        return result;
    }

    /// <summary>True when the text can be a path below an archive folder: not a path with a drive or a server.</summary>
    public static bool IsValidFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && !folder.Contains(':') && !folder.TrimStart().StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>
    /// What Settings says next to the button that leaves the proposed folders out: how many they are and
    /// which ones, so that the user sees them before accepting. Empty when there are none. They are on a
    /// few lines, not one each: the window is not tall enough for a list of eleven.
    /// </summary>
    public static string Offer(IReadOnlyList<string> notLeftOutYet)
    {
        ArgumentNullException.ThrowIfNull(notLeftOutYet);
        if (notLeftOutYet.Count == 0) return "";
        return UiText.Format("Excl.Suggest", notLeftOutYet.Count) + Environment.NewLine + string.Join(",   ", notLeftOutYet);
    }

    /// <summary>
    /// The line Settings shows under an archive: how many of its folders are left out, or that some could
    /// be. Empty when there is nothing to say.
    /// </summary>
    public static string Note(RootConfig root, int suggestionsNotApplied)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.ExcludeFolders.Count > 0) return UiText.Format("Excl.Note.Count", root.ExcludeFolders.Count);
        return suggestionsNotApplied > 0 ? UiText.Get("Excl.Note.Suggested") : "";
    }
}
