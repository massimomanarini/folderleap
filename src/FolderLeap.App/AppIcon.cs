namespace FolderLeap.App;

/// <summary>
/// The application icon, embedded in the executable so that it is also there in a single-file publish.
/// </summary>
internal static class AppIcon
{
    const string ResourceName = "FolderLeap.App.Assets.folderleap.ico";

    /// <summary>All sizes: Windows picks the right one for title bars and Alt+Tab.</summary>
    public static Icon ForWindows { get; } = Load(null);

    /// <summary>The frame that matches the small-icon size of the system, so it stays sharp on high-DPI screens.</summary>
    public static Icon ForTray { get; } = Load(SystemInformation.SmallIconSize);

    static Icon Load(Size? size)
    {
        try
        {
            using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName);
            if (stream is not null) return size is Size s ? new Icon(stream, s) : new Icon(stream);
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            // Fall through: a damaged resource must not prevent the program from starting.
        }
        // Reached only if the embedded icon is missing or unreadable, which would be a build mistake.
        return SystemIcons.Application;
    }
}
