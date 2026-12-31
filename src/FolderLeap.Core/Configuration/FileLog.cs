using System.Globalization;

namespace FolderLeap.Core;

/// <summary>
/// Small rotating text log. By rule it never receives file or folder names: callers log
/// archive numbers, counts, durations and error types only.
/// </summary>
public sealed class FileLog(string path, long maxBytes = 1_000_000)
{
    readonly Lock _gate = new();

    public void Write(string message)
    {
        try
        {
            lock (_gate)
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > maxBytes) File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Logging must never break the program.
        }
    }

    /// <summary>The last lines written, oldest first. Empty when the file cannot be read.</summary>
    public List<string> Tail(int lines)
    {
        try
        {
            lock (_gate)
            {
                if (!File.Exists(path)) return [];
                var all = File.ReadAllLines(path);
                return all.Skip(Math.Max(0, all.Length - lines)).ToList();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
