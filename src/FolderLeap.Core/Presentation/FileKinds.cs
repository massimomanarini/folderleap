namespace FolderLeap.Core;

public static class FileKinds
{
    static readonly string[] CloudShortcutExtensions =
    [
        ".gdoc", ".gsheet", ".gslides", ".gdraw", ".gform", ".gmap", ".gsite", ".gtable", ".gjam", ".gscript",
    ];

    /// <summary>
    /// Google documents exist on disk only as small link files. They open in the browser, but attaching
    /// or copying one attaches the link, not the document.
    /// </summary>
    public static bool IsCloudShortcut(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        foreach (var extension in CloudShortcutExtensions)
            if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
