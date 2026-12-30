namespace FolderLeap.Core;

public enum EnterAction
{
    /// <summary>No file dialog involved: open the folder in Explorer or the file with its program.</summary>
    OpenNormally,
    /// <summary>Move the dialog to a folder. The file name box ends as it was found.</summary>
    NavigateDialog,
    /// <summary>Open dialog only: write the full path of the file and confirm.</summary>
    ChooseFileInDialog,
    /// <summary>Do not drive the dialog: copy the path so the user can paste it.</summary>
    CopyPath,
}

/// <summary>What Enter does for one result when a given kind of dialog was in front.</summary>
/// <param name="Text">Text to put in the file name box; null when nothing is written.</param>
/// <param name="Folder">The folder the dialog should show afterwards (no trailing separator), or the path to copy.</param>
public sealed record DialogPlan(EnterAction Action, string? Text, string? Folder);

/// <summary>
/// The rules of section 6.3 of the specification. Paths are Windows paths and are handled as text,
/// so the rules behave the same on any platform the tests run on.
/// </summary>
public static class DialogPlanner
{
    /// <summary>Longest text a file dialog accepts in its name box (MAX_PATH - 1).</summary>
    public const int MaxDialogPathLength = 259;

    public static DialogPlan Plan(DialogKind kind, bool itemIsDirectory, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        if (kind == DialogKind.None) return new DialogPlan(EnterAction.OpenNormally, null, null);

        string folder = itemIsDirectory ? TrimSeparator(fullPath) : ParentOf(fullPath);
        if (kind == DialogKind.FolderPicker || !IsSafeForDialog(fullPath) || !IsSafeForDialog(folder))
            return new DialogPlan(EnterAction.CopyPath, null, folder);

        // Only a dialog known to be an Open dialog ever receives a file name.
        if (kind == DialogKind.Open && !itemIsDirectory)
            return new DialogPlan(EnterAction.ChooseFileInDialog, fullPath, folder);

        // Save, uncertain, or a folder in an Open dialog: go there, and nothing else.
        return new DialogPlan(EnterAction.NavigateDialog, FolderText(folder), folder);
    }

    /// <summary>
    /// A folder is always written with a trailing backslash. Without it, a Save dialog given a folder
    /// that no longer exists could take the text as the name of a new file.
    /// </summary>
    public static string FolderText(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return folder.EndsWith('\\') ? folder : folder + "\\";
    }

    /// <summary>The folder that contains a file, as text. A drive root keeps its backslash.</summary>
    public static string ParentOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string trimmed = TrimSeparator(path);
        int cut = trimmed.LastIndexOf('\\');
        if (cut < 0) return trimmed;
        string parent = trimmed[..cut];
        if (parent.Length == 2 && parent[1] == ':') return parent + "\\";          // C:\file -> C:\
        if (parent.StartsWith(@"\\", StringComparison.Ordinal) && parent.IndexOf('\\', 2) < 0) return trimmed;   // \\server\share has no parent
        return parent.Length == 0 ? trimmed : parent;
    }

    /// <summary>
    /// Only absolute paths without characters that a file dialog reads as commands: wildcards turn the text
    /// into a filter, quotes into a list of files. Too long a path is not typed either.
    /// </summary>
    public static bool IsSafeForDialog(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > MaxDialogPathLength) return false;
        bool drive = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';
        bool unc = path.Length >= 5 && path.StartsWith(@"\\", StringComparison.Ordinal) && path[2] != '\\' && path[2] != '?' && path[2] != '.';
        if (!drive && !unc) return false;
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (c < ' ' || c is '*' or '?' or '"' or '<' or '>' or '|' or '/') return false;
            if (c == ':' && i != 1) return false;
        }
        return true;
    }

    /// <summary>
    /// True when the address bar of a dialog shows <paramref name="folder"/>. The bar's text is the path
    /// after a label in the language of Windows ("Address: C:\Data"), so only the end is compared.
    /// </summary>
    public static bool AddressShows(string? addressText, string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (string.IsNullOrWhiteSpace(addressText)) return false;
        string shown = addressText.Trim().TrimEnd('\\');
        string wanted = folder.TrimEnd('\\');
        if (wanted.Length == 0 || !shown.EndsWith(wanted, StringComparison.OrdinalIgnoreCase)) return false;
        int before = shown.Length - wanted.Length - 1;
        return before < 0 || shown[before] == ' ' || shown[before] == ':';
    }

    /// <summary>
    /// Save dialogs are recognized but NOT driven. On a real Windows 11 (30 December 2026) the modern Save dialog
    /// ignored the folder written into its name box and confirmed the save with the proposed name.
    /// Until there is a way that cannot save, checked on real dialogs, the path is only copied.
    /// </summary>
    static bool IsDriven(DialogKind kind) => kind is DialogKind.Open or DialogKind.None;

    /// <summary>What the application does on Enter. The full rules of <see cref="Plan"/>, limited to dialogs proven safe.</summary>
    public static DialogPlan PlanForUser(DialogKind kind, bool itemIsDirectory, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        return IsDriven(kind)
            ? Plan(kind, itemIsDirectory, fullPath)
            : new DialogPlan(EnterAction.CopyPath, null, itemIsDirectory ? TrimSeparator(fullPath) : ParentOf(fullPath));
    }

    /// <summary>The text that says what <see cref="PlanForUser"/> will do.</summary>
    public static string HintKeyForUser(DialogKind kind, bool itemIsDirectory) =>
        kind is DialogKind.Save or DialogKind.UncertainFileDialog ? "Hint.Dialog.Save.Copy" : HintKey(kind, itemIsDirectory);

    /// <summary>Key of the line that tells the user what Enter will do.</summary>
    public static string HintKey(DialogKind kind, bool itemIsDirectory) => kind switch
    {
        DialogKind.Open => itemIsDirectory ? "Hint.Dialog.Open.Folder" : "Hint.Dialog.Open.File",
        DialogKind.Save or DialogKind.UncertainFileDialog => itemIsDirectory ? "Hint.Dialog.Save.Folder" : "Hint.Dialog.Save.File",
        DialogKind.FolderPicker => "Hint.Dialog.Picker",
        _ => "Search.Hint",
    };

    static string TrimSeparator(string path)
    {
        // "C:\" stays as it is: without the backslash it would mean "the current folder of drive C".
        if (path.Length == 3 && path[1] == ':' && path[2] == '\\') return path;
        return path.Length > 1 && path.EndsWith('\\') ? path.TrimEnd('\\') : path;
    }
}
