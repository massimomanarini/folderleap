namespace FolderLeap.Core.Tests;

/// <summary>A scratch folder under the system temp folder, removed at the end of the test.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Root = Path.Combine(Path.GetTempPath(), "folderleap-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Creates folders ("a/b/") and empty files ("a/b/c.txt"), with their parents.</summary>
    public TempFolder Make(params string[] relativePaths)
    {
        foreach (var relative in relativePaths)
        {
            string full = PathOf(relative.TrimEnd('/'));
            if (relative.EndsWith('/'))
            {
                Directory.CreateDirectory(full);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, []);
        }
        return this;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover scratch folder must not fail a test.
        }
    }
}

/// <summary>Wraps a lister and makes chosen folders fail or answer slowly, to simulate network and permission problems.</summary>
public sealed class FaultyLister(IDirectoryLister inner) : IDirectoryLister
{
    public Dictionary<string, Func<Exception>> Failures { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Missing { get; } = new(StringComparer.Ordinal);

    /// <summary>Folders that take this long to answer, to simulate a slow archive.</summary>
    public Dictionary<string, TimeSpan> Delays { get; } = new(StringComparer.Ordinal);

    public int Calls { get; private set; }

    public bool DirectoryExists(string path) => !Missing.Contains(path) && inner.DirectoryExists(path);

    public IEnumerable<DirectoryItem> List(string path)
    {
        Calls++;
        if (Delays.TryGetValue(path, out var delay)) Thread.Sleep(delay);
        if (Failures.TryGetValue(path, out var failure)) throw failure();
        return inner.List(path);
    }
}
